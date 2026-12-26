using GameServer.Core.Protocol;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.Protocol.Login;

/// <summary>What the headless player does in and between fights: the caster's turn, the dodge roll held for a sprint, supports and orbs.</summary>
internal sealed partial class Poe2HeadlessPlayer
{
    // Unearth is worth its cast for this many corpses in a fight; its cast time, which the session leaves to the client.
    const int RaiseAt = 2;
    const double UnearthSeconds = 0.95, PackSize = 15, ShotWidth = 4, RetryCast = 0.1;
    // With fewer minions a single corpse is worth it. A curse lands 1.5 s after its cast; an offering takes one of at least so many skeletons.
    const int FewMinions = 4, CurseAt = 4, OfferAt = 5;
    // Raging Spirits come two at a time with each fire spell; a small group dies before they pay.
    const int SpiritsAt = 3, SpiritsMost = 10, ContagionAt = 3;
    // One that a curse did not hold on, as some monsters take none, is not cursed again before it would have run out.
    const double CurseAgain = 2.5, CurseStays = 8, ContagionBefore = 20, CommandWithin = 40, CommandAgain = 1.5;
    // A boss lives long enough to hurt her; a pack is best dead soon. Vulnerability does nothing on this server.
    static readonly string[] BossCurses = ["EnfeeblePlayer", "TemporalChainsPlayer", "DespairPlayer"], PackCurses = ["DespairPlayer", "EnfeeblePlayer", "TemporalChainsPlayer"], Offerings = ["PainOfferingPlayer", "BoneOfferingPlayer"];
    static readonly byte[] PressDodge = [0x02, 0xe6, 0, 1];
    double _nextCurse, _curseAgain, _nextCommand, _nextRoll;
    uint _lastCursed;
    volatile bool _sprint;
    bool _dodgeHeld;

    // The roll's key held down while walking: the roll goes over into a sprint, until the key is let go, a stop or a skill.
    void Sprint((int X, int Y) direction, bool free, double now)
    {
        bool wanted = _sprint && free && direction != default;
        if (!wanted && _dodgeHeld)
        {
            session.Handle(ReleaseDodge, now);
            _dodgeHeld = false;
        }
        if (!wanted || session.Sprinting || now < _nextRoll || !session.Walk.Walking) return;
        session.Handle(PressDodge, now);
        session.Handle(Use(Poe2StartingSkills.DodgeRollId, null, direction.X, direction.Y), now);
        _dodgeHeld = true;
        _nextRoll = now + InstanceSessionPoe2.DodgeRollSeconds;
        _nextAttack = Math.Max(_nextAttack, now + InstanceSessionPoe2.SprintStartDelay);
    }

    // A click on the support gem and one on the skill gem's free socket. What does not go in is put back.
    void Socket(uint support, string gem, double now)
    {
        if (session.Held is not null || session.AgentSocketFor(support, gem) is not { } to || session.MainInventory.FirstOrDefault(e => e.Id == support) is not { } from) return;
        session.Handle(Lift(session.AgentBag, support), now);
        var click = new LoginWriter().U16(Poe2Build.Is100 ? InstanceItemsPoe2.PickUpId : InstanceItemsPoe2.PlaceId).U8(0).U32(to.Inventory).U32(to.Item).U32((uint)to.Socket);
        session.Handle((Poe2Build.Is100 ? click : click.U8(0)).U8(0xff).U16(0).ToArray(), now);
        if (session.Held is not null)
            session.Handle(new LoginWriter().U16(InstanceItemsPoe2.GridPlaceId).U8(0).U32(session.AgentBag).U32(from.X).U32(from.Y).U8(0).U16(0).ToArray(), now);
    }

    // A currency orb used on a thing that is worn or in the bag, as a scroll is.
    void UseOrb(uint orb, string slot, double now)
    {
        if (session.AgentView(now, 0) is not { } bag || bag.Orbs.All(o => o.Id != orb) || bag.Gear.FirstOrDefault(g => g.Slot == slot) is not { Identified: true } gear) return;
        session.Handle(new LoginWriter().U16(InstanceItemsPoe2.UseOnId).U8(0).U32(session.AgentBag).U32(orb).U32(session.AgentSlot(slot)!.Value.Inventory).U32(gear.Id).ToArray(), now);
    }

    // A minion Witch's turn (agent/README.md, "The Witch"): Bone Constructs from the corpses, Ice Nova when something is
    // close, a curse first on a pack or a boss, Contagion on a pack, Essence Drain on what has it, an offering, a Flame Wall
    // for Raging Spirits, and the wand's own bolt the rest of the time.
    void Cast(uint bolt, AgentMonster? target, AgentSnapshot view, (int X, int Y) at, double now)
    {
        var monsters = view.Monsters;
        if (view.Raisable >= (target is null || view.Minions.Count < FewMinions ? 1 : RaiseAt)
            && session.AgentSpell("UnearthPlayer", now) is { } unearth && session.AgentCorpse(now) is { } corpse)
        {
            Do(unearth, null, corpse.X - at.X, corpse.Y - at.Y, UnearthSeconds);
            return;
        }
        if (target is null) return;
        int Round(AgentMonster m) => monsters.Count(o => Math.Abs(o.X - m.X) + Math.Abs(o.Y - m.Y) <= PackSize);
        bool big = target.Rarity is "Rare" or "Unique";
        int pack = Round(target);
        bool worth = big || pack >= SlamAt;
        // A command costs no time and no mana: the minions go for what goes for the player, which turns it on them.
        if (now >= _nextCommand && (monsters.FirstOrDefault(m => m.OnYou && m.Distance <= CommandWithin) ?? (big ? target : null)) is { } hold)
        {
            foreach (uint commanded in session.AgentCommands)
            {
                session.Handle(Use(commanded, hold.Id, (int)hold.X, (int)hold.Y), now);
                session.Handle(ReleaseButton, now);
            }
            _nextCommand = now + CommandAgain;
        }
        if (session.AgentSpell("IceNovaPlayer", now) is { } nova && monsters.Count(m => m.Distance <= SlamReach) >= SlamAt) { On(nova, target); return; }
        int mana = view.Player.Mana.Current;
        int Costs(string gem) => view.Gems.FirstOrDefault(g => g.Name == gem)?.Mana ?? 0;
        // A curse costs as much as seven Essence Drains: for a big one, and for a pack only out of a full pool.
        if ((big || pack >= CurseAt && mana * 10 >= view.Player.Mana.Maximum * 9) && !target.Cursed && now >= (target.Id == _lastCursed ? _curseAgain : _nextCurse)
            && session.AgentCurse(target.Rarity == "Unique" ? BossCurses : PackCurses, target.Level, now) is { } curse)
        {
            (_nextCurse, _curseAgain, _lastCursed) = (now + CurseAgain, now + CurseStays, target.Id);
            On(curse, target);
            return;
        }
        // On one or two Essence Drain does several times as much for less mana; without it Contagion takes pairs too. With it,
        // Contagion is for the way in: with something at her its second is better spent on what comes.
        var drain = session.AgentSpell("EssenceDrainPlayer", now);
        bool drains = view.Gems.Any(g => g.Name == "Essence Drain");
        if (pack >= (drains ? ContagionAt : SlamAt) && !(drains && monsters.Any(m => m.OnYou && m.Distance <= ContagionBefore)) && session.AgentSpell("ContagionPlayer", now) is { } contagion)
        {
            // Another one of the pack may have it already, and passes it on as it dies.
            var fresh = monsters.Where(m => Math.Abs(m.X - target.X) + Math.Abs(m.Y - target.Y) <= PackSize && !session.AgentAfflicted(m.Id, contagion, now)).ToList();
            if (fresh.Contains(target) || fresh.Count * 2 > pack) { On(contagion, fresh.Contains(target) ? target : fresh.MaxBy(Round)!); return; }
        }
        // Essence Drain on the target, then on the rest of the pack while the mana for Unearth stays; on a weak one alone only with mana to spare.
        if (drain is { } dot)
        {
            bool Free(AgentMonster m) => !session.AgentAfflicted(m.Id, dot, now) && Open(m);
            if (Free(target) && (worth || mana * 2 >= view.Player.Mana.Maximum)) { On(dot, target); return; }
            if (mana >= Costs("Essence Drain") + Costs("Unearth") && monsters.Where(m => m.Aggro && m.Distance <= CommandWithin
                && Math.Abs(m.X - target.X) + Math.Abs(m.Y - target.Y) <= PackSize && Free(m)).MaxBy(m => m.Life) is { } next) { On(dot, next); return; }
        }
        if (big && view.Minions.Count >= OfferAt && !session.AgentOffered(now) && Offerings.Select(o => session.AgentSpell(o, now)).FirstOrDefault(o => o is not null) is { } offering
            && session.AgentSkeleton(now) is { } bones)
        {
            Do(offering, null, bones.X - at.X, bones.Y - at.Y, RetryCast);
            return;
        }
        // The mana for the next Essence Drain and Unearth stays.
        if ((big || pack >= SpiritsAt) && session.AgentRagingSpirits < SpiritsMost
            && mana >= Costs("Flame Wall") + Costs("Essence Drain") + Costs("Unearth") && session.AgentSpell("FlameWallPlayer", now) is { } wall)
        {
            On(wall, target);
            return;
        }
        On(bolt, target);

        // Whether a shot at it does not hit another one before.
        bool Open(AgentMonster m) => monsters.All(o => o.Id == m.Id || o.Distance >= m.Distance
            || ((o.X - at.X) * (m.X - at.X) + (o.Y - at.Y) * (m.Y - at.Y)) / m.Distance is var along && (along <= 0 || o.Distance * o.Distance - along * along > ShotWidth * ShotWidth));
        void On(uint skill, AgentMonster m) => Do(skill, m.Id, (int)m.X, (int)m.Y, RetryCast);
        void Do(uint skill, uint? on, int x, int y, double seconds)
        {
            session.Handle(Use(skill, on, x, y), now);
            session.Handle(ReleaseButton, now);
            _nextAttack = now + seconds;
        }
    }
}

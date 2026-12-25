using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using GameServer.Core.Protocol.Instance;

namespace GameServer.Gateway.Tests;

public class Poe2AgentFeedTests
{
    static InstanceSessionPoe2 Session()
    {
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(200, 200, 58, Mana: 30, Name: "Tinker"), walkable: (_, _) => true,
            monsters: [new Poe2Monster("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 2,
                new MonsterObjectPoe2(210, 200, 20, MonsterObjectPoe2.BaseComponents))]);
        session.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0);
        return session;
    }

    // One test: the feed's current session is the process's.
    [Fact]
    public async Task The_feed_serves_the_current_session_on_loopback_until_it_ends()
    {
        await using var feed = new Poe2AgentFeed(0, CancellationToken.None);
        using var http = new HttpClient { BaseAddress = new($"http://127.0.0.1:{feed.Port}"), Timeout = TimeSpan.FromSeconds(5) };

        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await http.GetAsync("/state")).StatusCode);
        Assert.Contains("\"in_world\":false", await http.GetStringAsync("/health"));

        var session = Session();
        var source = new Poe2AgentFeed.Source(r => session.AgentView(0, r), r => session.AgentMapView(0, r));
        Poe2AgentFeed.Attach(source);
        try
        {
            using var state = JsonDocument.Parse(await http.GetStringAsync("/state"));
            var player = state.RootElement.GetProperty("player");
            Assert.Equal("Tinker", player.GetProperty("name").GetString());
            Assert.Equal(58, player.GetProperty("life").GetProperty("current").GetInt32());
            Assert.Equal(10, Assert.Single(state.RootElement.GetProperty("monsters").EnumerateArray()).GetProperty("distance").GetDouble());
            using var near = JsonDocument.Parse(await http.GetStringAsync("/state?radius=5"));
            Assert.Empty(near.RootElement.GetProperty("monsters").EnumerateArray());
            using var map = JsonDocument.Parse(await http.GetStringAsync("/map?radius=3"));
            Assert.Equal(7, map.RootElement.GetProperty("rows").GetArrayLength());

            Assert.Equal(HttpStatusCode.MethodNotAllowed, (await http.PostAsync("/state", new StringContent("{}"))).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await http.GetAsync("/state?radius=-1")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync("/move")).StatusCode);
            using var rebound = new HttpRequestMessage(HttpMethod.Get, "/state") { Headers = { Host = "evil.example" } };
            Assert.Equal(HttpStatusCode.Forbidden, (await http.SendAsync(rebound)).StatusCode);

            // Only the headless player's session takes input, and only as JSON: a web page cannot send that here unasked.
            Task<HttpResponseMessage> Act(string text, string type = "application/json") => http.PostAsync("/act", new StringContent(text, Encoding.UTF8, type));
            Assert.Equal(HttpStatusCode.MethodNotAllowed, (await Act("{}")).StatusCode);
            var asked = new List<Poe2AgentCommand>();
            var headless = source with { Act = command => { asked.Add(command); return command.Problem(); } };
            Poe2AgentFeed.Attach(headless);
            Assert.Equal(HttpStatusCode.OK, (await Act("""{"move":[1,-1],"attack":true,"aim":[2.5,0],"pick_up":7}""")).StatusCode);
            var command = Assert.Single(asked);
            Assert.Equal([1, -1], command.Move!);
            Assert.Equal([2.5, 0], command.Aim!);
            Assert.Equal((true, 7u, false), (command.Attack, command.PickUp, command.Respawn));
            Assert.Equal(HttpStatusCode.UnsupportedMediaType, (await Act("""{"respawn":true}""", "text/plain")).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await Act("""{"flask":9}""")).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await Act("{")).StatusCode);
            Assert.Equal(HttpStatusCode.MethodNotAllowed, (await http.PostAsync("/state", new StringContent("{}"))).StatusCode);
            Poe2AgentFeed.Attach(source);

            // The next area's session replaces this one before this one ends.
            var next = new Poe2AgentFeed.Source(_ => null, _ => null);
            Poe2AgentFeed.Attach(next);
            Poe2AgentFeed.Detach(source);
            Poe2AgentFeed.Attach(source);
            Poe2AgentFeed.Detach(next);
            Assert.Contains("\"in_world\":true", await http.GetStringAsync("/health"));
        }
        finally { Poe2AgentFeed.Detach(source); }

        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await http.GetAsync("/state")).StatusCode);
    }

    [Fact]
    public async Task Silent_and_oversized_requests_do_not_stop_the_feed()
    {
        await using var feed = new Poe2AgentFeed(0, CancellationToken.None);
        using var silent = new TcpClient();
        await silent.ConnectAsync(IPAddress.Loopback, feed.Port);
        using var large = new TcpClient();
        await large.ConnectAsync(IPAddress.Loopback, feed.Port);
        await large.GetStream().WriteAsync(Encoding.ASCII.GetBytes(new string('a', 8 * 1024)));
        var answer = new byte[12];
        await large.GetStream().ReadExactlyAsync(answer).AsTask().WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("HTTP/1.1 400", Encoding.ASCII.GetString(answer));

        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
        Assert.Equal(HttpStatusCode.OK, (await http.GetAsync($"http://127.0.0.1:{feed.Port}/health")).StatusCode);
    }
}

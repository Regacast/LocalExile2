"""The campaign act by act. An act's module has:

TOWN            its camp's area
OPEN            the flags that open the act, () for the first: before that none of its steps count
STEPS           its quests as Step rows, in the order they are taken when several can be done
NEXT_TO         area -> the areas its exits lead to on foot
CLOSED_UNTIL    (area, area) -> the flag that opens the way between them
ROUTE           (area, level) rows: where to gain levels, in the order of the act
TELLS           (area, area it leads to or step) or area -> how speedrunners find the way there, where it is not along the wall
THROUGH         (area, area it leads to) -> the end of the type of a place the way there leads through; may be left out
TOP_FLOOR       (area, step) whose place is on the area's last floor: new stairs are taken as soon as they are seen; may be left out
NAMES           area -> its name, for the map page
"""
from typing import NamedTuple


class Step(NamedTuple):
    id: str
    area: str
    kind: str           # a landmark's kind in the feed
    targets: tuple      # the ends of the landmark types it is done at
    level: int          # the character's, to start it
    done: tuple         # any one of these groups of flags means it is done
    words: str
    needs: tuple = ()   # flags without which it cannot be done yet
    main: bool = False  # the way through the act is closed until it is done; the main steps come one after the other
    bonus: str = ""     # what stays with the character
    beside: bool = False    # a main step that can be done before the main one above it


POINTS = "2 passive points and 2 weapon set points for good"


def past(steps, last, flag):
    """The steps with the main ones up to one of them also done by a flag: whoever has it is past the way there."""
    upto = [s.id for s in steps].index(last)
    return [s._replace(done=((flag,), *s.done)) if s.main and k <= upto else s for k, s in enumerate(steps)]

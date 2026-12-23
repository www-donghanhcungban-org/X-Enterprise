"""A lookup result that is still the exact text the console prints, plus its parts for the desktop page."""

import re
from dataclasses import asdict, dataclass


@dataclass(frozen=True)
class Source:
    ref: str
    text: str
    file: str = ""  # Relative to the project. Empty for memory.
    line: int = 0  # Line in DU-AN.md or row in the sheet.
    chosen: bool = False


def cite(ref, text, chosen=False):
    place = re.fullmatch(r"(DU-AN\.md):(\d+)|(.+\.xlsx) › .+!(\d+)", ref)
    if not place:
        return Source(ref, text, chosen=chosen)
    return Source(ref, text, place[1] or place[3], int(place[2] or place[4]), chosen)


@dataclass(eq=False, repr=False)
class Answer(str):
    """Compares and prints as `plain`. The other fields never change what the console shows."""

    plain: str
    kind: str  # table, model, sources, files, drawing, file, image, unknown
    text: str = ""
    heading: str = ""
    sources: tuple = ()
    files: tuple = ()
    more: bool = False

    def __new__(cls, plain, *_, **__):
        return super().__new__(cls, plain)

    def parts(self):
        return {
            "kind": self.kind,
            "title": self.heading,
            "text": self.text,
            "sources": [asdict(source) for source in self.sources],
            "files": list(self.files),
            "more": self.more,
        }

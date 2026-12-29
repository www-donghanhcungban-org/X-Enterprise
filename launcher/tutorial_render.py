"""Draw a prepared lesson frame by frame. Runs inside X-Studio's own environment, started by tutorial.py.

X-Studio decides the pace of the scenes, writes the subtitles and drives FFmpeg. The picture is ours: its
stock card is one still image per scene, while a software lesson needs a camera, a pointer and live captions.
"""

import json
import os
import random
import subprocess
import sys
import wave
from array import array
from concurrent.futures import ProcessPoolExecutor, as_completed
from dataclasses import dataclass
from functools import cache, lru_cache
from pathlib import Path
from typing import Any

from PIL import Image, ImageDraw, ImageFilter, ImageFont

FPS = 30
# Cùng màu với Explorer để ảnh chụp và khung hình liền nhau.
BACK, RAISED, LINE, INK, SOFT, FAINT, MINT = (
    *("#0B100F", "#161D1B", "#2A3532", "#F1F6F4", "#B4C2BD", "#8A9994"),
    "#92F2C6",
)
LABELS = {
    "vi": {"act": "Làm theo", "ai": "Giọng đọc AI", "before": "Trước", "after": "Sau"},
    "en": {"act": "Try it", "ai": "AI voice", "before": "Before", "after": "After"},
}
# Lời đọc bắt đầu sau khi chuyển cảnh gần xong.
LEAD = 0.4
CHANGE = 0.55


@dataclass(frozen=True)
class Look:
    """One kind of video: its frame, where things sit, and how it moves."""

    name: dict[str, str]
    size: tuple[int, int]
    text: tuple[int, int, int]
    shot: tuple[int, int, int, int]
    captions: tuple[int, int]
    transition: str
    camera: str
    title: int = 54
    center: bool = False


KINDS = {
    "huong-dan": Look(
        {"vi": "HƯỚNG DẪN", "en": "TUTORIAL"},
        *((1920, 1080), (64, 88, 476), (600, 84, 1856, 914), (962, 34)),
        *("slide", "focus"),
    ),
    "gioi-thieu": Look(
        {"vi": "GIỚI THIỆU", "en": "INTRODUCING"},
        *((1920, 1080), (260, 40, 1400), (345, 150, 1575, 940), (972, 34)),
        *("zoom", "drift", 50, True),
    ),
    "meo": Look(
        {"vi": "MẸO NHANH", "en": "QUICK TIP"},
        *((1080, 1920), (64, 150, 952), (48, 560, 1032, 1390), (1470, 58)),
        *("push", "focus", 74),
    ),
    "co-gi-moi": Look(
        {"vi": "CÓ GÌ MỚI", "en": "WHAT'S NEW"},
        *((1920, 1080), (64, 88, 476), (600, 84, 1856, 914), (962, 34)),
        *("wipe", "drift"),
    ),
    "so-sanh": Look(
        {"vi": "TRƯỚC VÀ SAU", "en": "BEFORE AND AFTER"},
        *((1920, 1080), (260, 40, 1400), (345, 150, 1575, 940), (972, 34)),
        *("fade", "still", 50, True),
    ),
}
TRANSITIONS = {"fade", "slide", "push", "zoom", "wipe", "none"}


def clamp(value: float) -> float:
    return min(1.0, max(0.0, value))


def out(value: float) -> float:
    return 1 - (1 - clamp(value)) ** 3


def smooth(value: float) -> float:
    value = clamp(value)
    return value * value * (3 - 2 * value)


@cache
def font(size: int, strong: bool = False) -> Any:
    path = Path("C:/Windows/Fonts") / ("seguisb.ttf" if strong else "segoeui.ttf")
    return ImageFont.truetype(path, size) if path.is_file() else ImageFont.load_default(size)


def wrap(text: str, size: int, width: float, strong: bool) -> list[str]:
    rows = [""]
    for word in text.split():
        longer = f"{rows[-1]} {word}".strip()
        if rows[-1] and font(size, strong).getlength(longer) > width:
            rows.append(word)
        else:
            rows[-1] = longer
    return rows


def balance(words: list[dict[str, Any]], most: int) -> list[list[dict[str, Any]]]:
    """Cut a long sentence into captions of similar length, after a comma where one is near."""
    texts = [word["text"] for word in words]
    total = len(" ".join(texts))
    target = total / -(-total // most)
    best: list[tuple[float, int]] = [(0.0, 0)]
    for end in range(1, len(texts) + 1):
        choices = []
        for start in range(end - 1, -1, -1):
            length = len(" ".join(texts[start:end]))
            if length > most and start < end - 1:
                break
            smooth_cut = end == len(texts) or texts[end - 1].endswith((",", ";", ":"))
            choices.append((best[start][0] + (length - target) ** 2 + (0 if smooth_cut else target), start))
        best.append(min(choices))
    parts, end = [], len(texts)
    while end:
        start = best[end][1]
        parts.insert(0, words[start:end])
        end = start
    return parts


def group(words: list[dict[str, Any]], offset: float, most: int) -> list[dict[str, Any]]:
    """Turn a scene's words into captions, one sentence at a time. A tiny opening joins the next sentence."""
    sentences: list[list[dict[str, Any]]] = [[]]
    for word in words:
        now = " ".join(item["text"] for item in sentences[-1])
        if now.endswith((".", "!", "?", "…")) and len(now) > 12:
            sentences.append([])
        sentences[-1].append(word)
    cues = [cue for sentence in sentences if sentence for cue in balance(sentence, most)]
    result = []
    for cue in cues:
        if cue:
            marks = [
                (word["text"], offset + word["start"], offset + word["start"] + word["duration"])
                for word in cue
            ]
            result.append({"start": marks[0][1], "end": marks[-1][2] + 0.25, "words": marks})
    for cue, following in zip(result, result[1:], strict=False):
        cue["end"] = min(cue["end"], following["start"])
    return result


class Scene:
    """Whatever stays still inside a scene is drawn once; `frame` only moves the camera, pointer and text."""

    def __init__(self, lesson: dict[str, Any], index: int) -> None:
        self.lesson, self.index = lesson, index
        self.data = lesson["scenes"][index]
        self.look = KINDS[lesson["kind"]]
        self.scale = 2 if lesson["quality"] == "4k" else 1
        self.labels = LABELS[lesson["lang"]]
        self.seconds = self.data["slot"]
        self.shots = [self.open(self.data[key]) for key in ("image", "after") if self.data.get(key)]
        if len(self.shots) == 2 and self.shots[1].size != self.shots[0].size:
            self.shots[1] = self.shots[1].resize(self.shots[0].size, Image.Resampling.LANCZOS)
        self.view = self.place_shot()
        self.bare = self.backdrop()
        self.full = self.bare.copy()
        self.pen = ImageDraw.Draw(self.full)
        self.blocks: list[tuple[tuple[int, int, int, int], float]] = []
        self.write()
        if self.shots:
            wide, high = self.view[2] - self.view[0], self.view[3] - self.view[1]
            self.rounded = Image.new("L", (wide, high), 0)
            ImageDraw.Draw(self.rounded).rounded_rectangle(
                (0, 0, wide - 1, high - 1), 16 * self.scale, fill=255
            )
        self.calm = self.settles()
        self.last: Image.Image | None = None

    def settles(self) -> float:
        """When every movement in the scene is over. Frames after this moment are all the same."""
        ends = [delay + 0.5 for _, delay in self.blocks]
        if self.shots:
            # Máy quay phóng tới vùng nhấn, hoặc lùi chậm; rồi vùng nhấn sáng lên.
            ends += [1.8, min(3.5, max(self.seconds, 1)) if self.look.camera == "drift" else 0.0]
            if len(self.shots) == 2:
                ends.append(0.3 * self.seconds + 1.8)
            if self.data.get("click"):
                ends.append(2.7)
        return max(ends, default=0.0) + 0.05

    def place_shot(self) -> tuple[int, int, int, int]:
        """A wide frame shows the whole screenshot, so its place takes the screenshot's own shape."""
        left, top, right, bottom = (value * self.scale for value in self.look.shot)
        if self.shots and self.look.size[0] > self.look.size[1]:
            wide, high = self.shots[0].size
            fit = min((right - left) / wide, (bottom - top) / high)
            across, down = round(wide * fit), round(high * fit)
            left += (right - left - across) // 2
            top += (bottom - top - down) // 2
            right, bottom = left + across, top + down
        return left, top, right, bottom

    @staticmethod
    def open(path: str) -> Image.Image:
        with Image.open(path) as source:
            return source.convert("RGB")

    def backdrop(self) -> Image.Image:
        size = tuple(value * self.scale for value in self.look.size)
        plain = Image.new("RGB", size, BACK)
        if not (self.look.center or self.look.size[1] > self.look.size[0]) or not self.shots:
            return plain
        # Nền là chính ảnh chụp, phóng to và làm mờ, nên mỗi cảnh có sắc thái riêng mà không cần ảnh trang trí.
        small = self.shots[0].resize((size[0] // 24, size[1] // 24)).filter(ImageFilter.GaussianBlur(3))
        return Image.blend(small.resize(size, Image.Resampling.BICUBIC), plain, 0.85)

    # ---- Chữ ----

    def text(
        self,
        value: str,
        y: float,
        size: int,
        color: str,
        lines: int,
        strong: bool = False,
        delay: float = 0.0,
        inset: int = 0,
    ) -> float:
        left, _, width = self.look.text
        room = (width - 2 * inset) * self.scale
        while size > 16:
            rows = wrap(value, size * self.scale, room, strong)
            if len(rows) <= lines and all(
                font(size * self.scale, strong).getlength(row) <= room for row in rows
            ):
                break
            size -= 1
        rows = rows[:lines]
        step = size * 1.3
        for number, row in enumerate(rows):
            face = font(size * self.scale, strong)
            x = (left + inset) * self.scale
            if self.look.center:
                x += (room - face.getlength(row)) / 2
            self.pen.text((x, (y + number * step) * self.scale), row, font=face, fill=color)
        bottom = y + len(rows) * step
        if not inset:
            self.block(y, bottom + size * 0.2, delay)
        return bottom

    def block(self, top: float, bottom: float, delay: float) -> None:
        left, _, width = self.look.text
        box = (left - 4, top - 2, left + width + 4, bottom)
        self.blocks.append((tuple(round(value * self.scale) for value in box), delay))  # type: ignore[arg-type] - luôn đủ bốn số

    def write(self) -> None:
        left, top, width = self.look.text
        scenes = len(self.lesson["scenes"])
        head = f"{self.look.name[self.lesson['lang']]}  ·  {self.index + 1}/{scenes}"
        if not self.shots:
            return self.poster(head)
        if self.look.size[1] > self.look.size[0]:
            # Khung dọc: chữ bám ngay trên ảnh, tiêu đề ngắn hay dài đều không hở.
            rows = len(wrap(self.data["title"], self.look.title, width, True))
            top = max(top, round(self.look.shot[1] - 56 - 65 - rows * self.look.title * 1.3))
        y = self.text(head, top, 22 if self.look.size[0] > 1100 else 30, MINT, 1, strong=True)
        y = self.text(
            self.data["title"],
            y + (4 if self.look.center else 26),
            self.look.title,
            INK,
            1 if self.look.center else 4,
            strong=True,
            delay=0.08,
        )
        if self.look.center:
            return None
        points = self.data.get("points")
        if points:
            y += 30
            for number, point in enumerate(points):
                dot = round(y + 20)
                self.pen.ellipse(
                    [value * self.scale for value in (left, dot - 6, left + 12, dot + 6)], fill=MINT
                )
                bottom = self.text(point, y, 30, INK, 3, inset=30)
                # Mỗi ý hiện ra đúng lúc lời đọc đi tới phần của nó.
                self.block(y, bottom + 6, 0.5 + number * max(0.35, (self.seconds - 1.5) / len(points)))
                y = bottom + 22
            return None
        if self.look.size[1] > self.look.size[0]:
            return None
        y += 44
        bare = self.full.copy()
        end = self.text(self.data["tip"], y + 62, 30, INK, 5, inset=28)
        self.full.paste(bare)
        frame = [value * self.scale for value in (left, y, left + width, end + 24)]
        self.pen.rounded_rectangle(frame, 16 * self.scale, fill=RAISED, outline=LINE, width=self.scale)
        self.text(self.labels["act"], y + 22, 20, MINT, 1, strong=True, inset=28)
        self.text(self.data["tip"], y + 62, 30, INK, 5, inset=28)
        self.block(y, end + 26, 0.2)
        return None

    def poster(self, head: str) -> None:
        """A scene without a screenshot: one large line, for the opening and the ending."""
        wide, high = self.look.size
        width = min(1400, wide - 128)
        self.look = Look(**{**self.look.__dict__, "text": ((wide - width) // 2, 0, width), "center": True})
        y = self.text(head, high * 0.3, 26, MINT, 1, strong=True)
        y = self.text(self.data["title"], y + 24, 96 if wide > 1100 else 88, INK, 4, strong=True, delay=0.1)
        self.text(self.data["tip"], y + 28, 38, SOFT, 3, delay=0.25)

    # ---- Ảnh chụp ----

    def window(self, t: float) -> tuple[float, float, float, float]:
        """The part of the screenshot the camera sees, with the same shape as its place on screen."""
        wide, high = self.shots[0].size
        shape = (self.view[2] - self.view[0]) / (self.view[3] - self.view[1])
        # Khung dọc cắt hai bên và lia máy; khung ngang thấy trọn ảnh.
        full = min(float(wide), high * shape)
        focus = self.data.get("focus")
        unit = wide / self.lesson["size"][0]
        start = goal = (full, wide / 2, high / 2)
        share = 0.0
        camera = self.look.camera
        if camera == "focus" and focus:
            x0, y0, x1, y1 = (value * unit for value in focus)
            need = max((x1 - x0) * 1.25, (y1 - y0) * 1.25 * shape)
            # Phóng tối đa 1,75 lần: ảnh chụp ở tỷ lệ 2 vẫn sắc nét.
            goal = (min(full, max(need, full / 1.75)), (x0 + x1) / 2, (y0 + y1) / 2)
            share = smooth((t - 0.7) / 1.1)
        elif camera == "drift":
            # Lùi máy chậm, dừng khi thấy trọn ảnh, nên không có chữ nào bị cắt ở mép lúc người xem đọc.
            start = (full / 1.08, start[1], start[2])
            share = smooth(t / min(3.5, max(self.seconds, 1)))
        width, cx, cy = (a + (b - a) * share for a, b in zip(start, goal, strict=True))
        height = width / shape
        left = min(max(0.0, cx - width / 2), wide - width)
        top = min(max(0.0, cy - height / 2), max(0.0, high - height))
        return left, top, left + width, min(high, top + height)

    def picture(self, t: float) -> Image.Image:
        size = (self.view[2] - self.view[0], self.view[3] - self.view[1])
        box = self.window(t)
        made = self.shots[0].resize(size, Image.Resampling.BICUBIC, box=box, reducing_gap=2.0)
        pen = ImageDraw.Draw(made)
        unit = self.shots[0].width / self.lesson["size"][0]
        zoom = size[0] / (box[2] - box[0])

        def place(x: float, y: float) -> tuple[float, float]:
            return (x * unit - box[0]) * zoom, (y * unit - box[1]) * zoom

        if len(self.shots) == 2:
            self.divide(made, box, t)
        focus = self.data.get("focus")
        light = smooth((t - 1.1) / 0.6)
        if focus and light > 0:
            pad = 5
            ring = [*place(focus[0] - pad, focus[1] - pad), *place(focus[2] + pad, focus[3] + pad)]
            whole = (ring[2] - ring[0]) * (ring[3] - ring[1])
            ring = [max(2, ring[0]), max(2, ring[1]), min(size[0] - 3, ring[2]), min(size[1] - 3, ring[3])]
            # Máy quay chưa lùi tới vùng nhấn thì chưa nhấn; vùng ló ra tới đâu thì sáng dần tới đó.
            across, down = max(0.0, ring[2] - ring[0]), max(0.0, ring[3] - ring[1])
            light *= smooth(across * down / whole) if min(across, down) >= 6 * self.scale else 0
        if focus and light > 0:
            mask = Image.new("L", size, round(255 * (1 - 0.5 * light)))
            ImageDraw.Draw(mask).rounded_rectangle(ring, 12 * self.scale, fill=255)
            made = Image.composite(made, Image.new("RGB", size, "black"), mask)
            pen = ImageDraw.Draw(made, "RGBA")
            pen.rounded_rectangle(
                ring, 12 * self.scale, outline=(146, 242, 198, round(255 * light)), width=3 * self.scale
            )
        click = self.data.get("click")
        if click:
            self.point(made, place(*click), size, t)
        return made

    def divide(self, made: Image.Image, box: tuple[float, float, float, float], t: float) -> None:
        """Before and after under one sliding edge: the old screen first, then a slow sweep to the new one."""
        wide, high = made.size
        share = 1 - smooth((t - 0.3 * self.seconds) / 1.8)
        edge = round(wide * share)
        shown = self.shots[1].resize(made.size, Image.Resampling.BICUBIC, box=box, reducing_gap=2.0)
        made.paste(shown.crop((edge, 0, wide, high)), (edge, 0))
        pen = ImageDraw.Draw(made)
        if 0 < edge < wide:
            pen.rectangle((edge - 2 * self.scale, 0, edge + 2 * self.scale, high), fill=MINT)
        # Nhãn đi cùng thanh trượt, ở phần dưới ảnh nơi ít nội dung nhất.
        face, y, gap = font(24 * self.scale, True), high * 0.76, 16 * self.scale
        for name, color in (("before", INK), ("after", MINT)):
            label = self.labels[name]
            length = face.getlength(label) + 2 * gap
            left = edge - gap - length if name == "before" else edge + gap
            if left >= gap and left + length <= wide - gap:
                pen.rounded_rectangle(
                    (left, y, left + length, y + 42 * self.scale), 10 * self.scale, fill=BACK, outline=LINE
                )
                pen.text((left + gap, y + 4 * self.scale), label, font=face, fill=color)

    def point(self, made: Image.Image, target: tuple[float, float], size: tuple[int, int], t: float) -> None:
        """A pointer glides in, clicks once, and leaves a ripple."""
        go = smooth((t - 1.0) / 0.9)
        if go <= 0:
            return
        x = size[0] * 0.62 + (target[0] - size[0] * 0.62) * go
        y = size[1] * 0.98 + (target[1] - size[1] * 0.98) * go
        pen = ImageDraw.Draw(made, "RGBA")
        since = t - 2.0
        if 0 <= since < 0.7:
            wave_size = (10 + 46 * out(since / 0.7)) * self.scale
            faded = round(230 * (1 - since / 0.7))
            pen.ellipse(
                (x - wave_size, y - wave_size, x + wave_size, y + wave_size),
                outline=(146, 242, 198, faded),
                width=4 * self.scale,
            )
        press = 1 - 0.14 * smooth(1 - abs(since) / 0.14) if abs(since) < 0.14 else 1.0
        arrow = pointer(round(44 * self.scale * press))
        made.paste(arrow, (round(x), round(y)), arrow)

    def frame(self, t: float) -> Image.Image:
        """A picture the caller may draw on. Most of a scene stands still, so its last frame is drawn once."""
        if t < self.calm:
            return self.draw(t)
        if self.last is None:
            self.last = self.draw(t)
        return self.last.copy()

    def draw(self, t: float) -> Image.Image:
        settled = all(t >= delay + 0.5 for _, delay in self.blocks)
        made = (self.full if settled else self.bare).copy()
        if not settled:
            for box, delay in self.blocks:
                share = out((t - delay) / 0.5)
                if share <= 0:
                    continue
                piece = self.full.crop(box)
                if share < 1:
                    piece = Image.blend(self.bare.crop(box), piece, share)
                made.paste(piece, (box[0], box[1] + round(22 * self.scale * (1 - share))))
        if self.shots:
            made.paste(self.picture(t), self.view[:2], self.rounded)
            left, top, right, bottom = self.view
            ImageDraw.Draw(made).rounded_rectangle(
                (left - 1, top - 1, right, bottom), 16 * self.scale, outline=LINE, width=self.scale
            )
        return made


@cache
def pointer(size: int) -> Image.Image:
    big = size * 4
    shape = [(0, 0), (0, 0.80), (0.19, 0.63), (0.32, 0.93), (0.45, 0.87), (0.33, 0.58), (0.58, 0.58)]
    arrow = Image.new("RGBA", (big, big))
    points = [(x * big * 0.94 + big * 0.03, y * big * 0.94 + big * 0.03) for x, y in shape]
    ImageDraw.Draw(arrow).polygon(points, fill="white", outline="#0B100F", width=round(big * 0.035))
    return arrow.resize((size, size), Image.Resampling.LANCZOS)


def change(kind: str, before: Image.Image, after: Image.Image, t: float) -> Image.Image:
    share = smooth(t / CHANGE)
    wide, high = after.size
    if kind == "none" or share >= 1:
        return after
    if kind == "push":
        made = Image.new("RGB", after.size)
        edge = round(wide * out(t / CHANGE))
        made.paste(before, (-edge, 0))
        made.paste(after, (wide - edge, 0))
        return made
    if kind == "slide":
        made = Image.blend(before, Image.new("RGB", after.size, BACK), 0.6 * share)
        made.paste(after, (round(wide * (1 - out(t / CHANGE))), 0))
        return made
    if kind == "wipe":
        made = before.copy()
        edge = round((wide + 12) * share)
        made.paste(after.crop((0, 0, min(edge, wide), high)))
        ImageDraw.Draw(made).rectangle((edge - 12, 0, edge, high), fill=MINT)
        return made
    if kind == "zoom":
        grow = 0.12 * share
        inner = (wide * grow / 2, high * grow / 2, wide * (1 - grow / 2), high * (1 - grow / 2))
        before = before.resize(after.size, Image.Resampling.BILINEAR, box=inner)
    return Image.blend(before, after, share)


class Overlay:
    """Captions that follow the voice word by word, the progress line and the AI label sit above every effect."""

    def __init__(self, lesson: dict[str, Any], cues: list[dict[str, Any]]) -> None:
        self.lesson, self.cues = lesson, cues
        self.look = KINDS[lesson["kind"]]
        self.scale = 2 if lesson["quality"] == "4k" else 1
        self.caption = lru_cache(64)(self._caption)

    def _caption(self, cue: int, said: int) -> Image.Image:
        size = self.look.captions[1] * self.scale
        face, words = font(size, True), self.cues[cue]["words"]
        room = (self.look.size[0] - (96 if self.look.size[0] < 1100 else 500)) * self.scale
        rows: list[list[int]] = [[]]
        for number, _ in enumerate(words):
            if rows[-1] and face.getlength(" ".join(words[n][0] for n in [*rows[-1], number])) > room:
                rows.append([])
            rows[-1].append(number)
        step, pad = round(size * 1.34), round(size * 0.55)
        lengths = [face.getlength(" ".join(words[n][0] for n in row)) for row in rows]
        made = Image.new("RGBA", (round(max(lengths)) + 2 * pad, step * len(rows) + pad))
        pen = ImageDraw.Draw(made)
        pen.rounded_rectangle(
            (0, 0, made.width - 1, made.height - 1), 14 * self.scale, fill=(11, 16, 15, 225)
        )
        for line, row in enumerate(rows):
            x = (made.width - lengths[line]) / 2
            for number in row:
                color = MINT if number == said else INK if number < said else SOFT
                pen.text((x, pad * 0.3 + line * step), words[number][0], font=face, fill=color)
                x += face.getlength(words[number][0] + " ")
        return made

    def draw(self, made: Image.Image, t: float) -> None:
        wide = made.width
        pen = ImageDraw.Draw(made)
        pen.rectangle((0, 0, wide, 6 * self.scale), fill=RAISED)
        pen.rectangle((0, 0, wide * t / self.lesson["seconds"], 6 * self.scale), fill=MINT)
        low = self.look.size[1] - 48
        pen.text(
            (40 * self.scale, low * self.scale),
            LABELS[self.lesson["lang"]]["ai"],
            font=font(20 * self.scale),
            fill=SOFT,
        )
        for number, cue in enumerate(self.cues):
            if cue["start"] <= t < cue["end"]:
                said = max((n for n, word in enumerate(cue["words"]) if word[1] <= t), default=0)
                label = self.caption(number, said)
                made.paste(label, ((wide - label.width) // 2, self.look.captions[0] * self.scale), label)
                break


def draw_scene(
    lesson: dict[str, Any], cues: list[dict[str, Any]], index: int, target: str, ffmpeg: str
) -> int:
    """Render one scene to its own file. The first frames mix in the scene before it."""
    scene = Scene(lesson, index)
    before = Scene(lesson, index - 1) if index else None
    overlay = Overlay(lesson, cues)
    start = sum(item["slot"] for item in lesson["scenes"][:index])
    first, last = round(start * FPS), round((start + scene.seconds) * FPS)
    kind = scene.data.get("transition") or scene.look.transition
    size = f"{scene.full.width}x{scene.full.height}"
    command = [
        *(
            ffmpeg,
            "-hide_banner",
            "-loglevel",
            "error",
            "-y",
            "-f",
            "rawvideo",
            "-pix_fmt",
            "rgb24",
            "-s",
            size,
        ),
        *("-r", str(FPS), "-i", "-", "-vf", "scale=out_color_matrix=bt709:out_range=tv,format=yuv420p"),
        *("-c:v", "libx264", "-preset", "medium", "-crf", "17", "-threads", "3", "-g", str(FPS * 2)),
        *("-color_primaries", "bt709", "-color_trc", "bt709", "-colorspace", "bt709", target),
    ]
    with subprocess.Popen(command, stdin=subprocess.PIPE) as encoder:  # noqa: S603 - pinned local FFmpeg
        assert encoder.stdin  # noqa: S101 - opened as a pipe
        for number in range(first, last):
            t = number / FPS - start
            made = scene.frame(t)
            if before and t < CHANGE:
                made = change(kind, before.frame(before.seconds + t), made, t)
            overlay.draw(made, number / FPS)
            encoder.stdin.write(made.tobytes())
        encoder.stdin.close()
        if encoder.wait():
            raise RuntimeError(f"FFmpeg dừng ở cảnh {index + 1}")
    return last - first


def effects(path: Path, seconds: float, moments: list[tuple[float, str]]) -> None:
    """Soft sweeps and clicks made here, so no sound library or licence is involved."""
    rate = 48_000
    track = array("h", bytes(2 * round(seconds * rate)))
    noise = random.Random(7)  # noqa: S311 - sound texture, not a secret
    for at, kind in moments:
        length = round(rate * (0.42 if kind == "sweep" else 0.045))
        low = 0.0
        for n in range(length):
            share = n / length
            if kind == "sweep":
                low += (0.02 + 0.10 * share) * (noise.uniform(-1, 1) - low)
                value = low * smooth(share * 2.5) * (1 - share) ** 1.6 * 0.30
            else:
                value = noise.uniform(-1, 1) * (1 - share) ** 7 * 0.16
            place = round(at * rate) + n
            if place < len(track):
                track[place] = max(-32767, min(32767, track[place] + round(value * 32767)))
    with wave.open(str(path), "wb") as file:
        file.setparams((1, 2, rate, 0, "NONE", ""))
        file.writeframes(track.tobytes())


def main() -> None:
    try:
        lesson = json.loads(sys.stdin.buffer.read())
    except (ValueError, RecursionError):
        raise SystemExit("JSON bài học không hợp lệ.") from None
    if (
        not isinstance(lesson, dict)
        or not isinstance(lesson.get("root"), str)
        or not lesson["root"].strip()
        or not isinstance(lesson.get("scenes"), list)
        or not lesson["scenes"]
        or not all(isinstance(scene, dict) for scene in lesson["scenes"])
        or not isinstance(lesson.get("kind"), str)
        or lesson["kind"] not in KINDS
    ):
        raise SystemExit("Yêu cầu dựng bài không hợp lệ.")
    root = Path(lesson["root"])

    def tell(share: float, note: str) -> None:
        print(json.dumps({"progress": round(share, 3), "note": note}, ensure_ascii=False), flush=True)

    if "stills" in lesson:
        stills = lesson["stills"]
        if (
            not isinstance(stills, list)
            or not stills
            or not all(
                isinstance(pair, list)
                and len(pair) == 2
                and type(pair[0]) is int
                and 0 <= pair[0] < len(lesson["scenes"])
                and type(pair[1]) in (int, float)
                and 0 <= pair[1] <= 20
                for pair in stills
            )
        ):
            raise SystemExit("Khung hình không hợp lệ.")
        for number, (index, t) in enumerate(stills):
            Scene(lesson, index).frame(t).save(root / f"still-{number}.png")
        return

    from studio import website_render as engine

    scenes = lesson["scenes"]
    slots, pace = engine.fit_slots([scene["duration"] for scene in scenes], lesson["seconds"])
    if pace > 1:
        raise SystemExit("Thời lượng quá ngắn so với lời đọc.")
    # Mốc cảnh rơi đúng vào khung hình, nên hình và tiếng không lệch dần.
    edges = [round(sum(slots[:n]) * FPS) / FPS for n in range(len(slots) + 1)]
    cues: list[dict[str, Any]] = []
    moments: list[tuple[float, str]] = []
    most = 40 if KINDS[lesson["kind"]].size[0] < 1100 else 76
    for scene, start, end in zip(scenes, edges, edges[1:], strict=False):
        scene["slot"] = end - start
        cues += group(scene["words"], start + LEAD, most)
        if start:
            moments.append((start, "sweep"))
        if scene.get("click"):
            moments.append((start + 2.0, "click"))
    lesson["seconds"] = edges[-1]
    ffmpeg = os.environ["STUDIO_WEBSITE_FFMPEG"]
    # Mỗi tiến trình kèm một FFmpeg ba luồng; chừa máy cho việc khác.
    workers = max(1, min(len(scenes), (os.cpu_count() or 4) // 5))
    done = 0
    with ProcessPoolExecutor(workers) as pool:
        waiting = [
            pool.submit(draw_scene, lesson, cues, index, str(root / f"scene-{index}.mp4"), ffmpeg)
            for index in range(len(scenes))
        ]
        for finished in as_completed(waiting):
            done += finished.result()
            tell(0.85 * done / round(edges[-1] * FPS), "Dựng hình")
    (root / "list.txt").write_text(
        "".join(f"file 'scene-{n}.mp4'\n" for n in range(len(scenes))), encoding="utf-8"
    )
    effects(root / "effects.wav", edges[-1], moments if lesson["effects"] else [])
    tell(0.88, "Ghép tiếng, phụ đề và cân âm lượng")
    inputs, chains = [], []
    both = "pan=stereo|c0=c0|c1=c0"
    for number, scene in enumerate(scenes):
        inputs += ["-i", scene["audio"]]
        chains.append(
            f"[{number + 2}:a]aresample=48000,adelay={round(LEAD * 1000)}:all=1,apad,atrim=duration={scene['slot']:.6f}[v{number}]"
        )
    chains.append(
        "".join(f"[v{n}]" for n in range(len(scenes)))
        + f"concat=n={len(scenes)}:v=0:a=1,loudnorm=I=-16:TP=-1.5:LRA=7:dual_mono=true,aresample=48000,{both}[voice]"
    )
    chains.append(f"[1:a]{both}[effects]")
    layers = "[voice][effects]"
    if lesson.get("music"):
        inputs += ["-stream_loop", "-1", "-i", lesson["music"]]
        fade = max(0.0, edges[-1] - 2)
        # Nhạc tự nhỏ lại khi có lời đọc.
        chains[-2] = chains[-2].replace("[voice]", ",asplit[voice][duck]")
        chains.append(
            f"[{len(scenes) + 2}:a]aresample=48000,aformat=channel_layouts=stereo,volume=0.16,afade=t=in:d=1,afade=t=out:st={fade}:d=2[bed]"
        )
        chains.append("[bed][duck]sidechaincompress=threshold=0.03:ratio=8:attack=60:release=500[low]")
        layers += "[low]"
    chains.append(
        f"{layers}amix=inputs={layers.count('[')}:duration=first:normalize=0,alimiter=limit=0.84:level=false[mix]"
    )
    engine.run(
        [
            *(
                ffmpeg,
                "-hide_banner",
                "-loglevel",
                "error",
                "-y",
                "-f",
                "concat",
                "-safe",
                "1",
                "-i",
                "list.txt",
            ),
            *(
                "-i",
                "effects.wav",
                *inputs,
                "-filter_complex",
                ";".join(chains),
                "-map",
                "0:v",
                "-map",
                "[mix]",
            ),
            *(
                "-c:v",
                "copy",
                "-c:a",
                "aac",
                "-b:a",
                "256k",
                "-ar",
                "48000",
                "-t",
                f"{edges[-1]:.6f}",
                "tutorial.mp4",
            ),
        ],
        cwd=root,
    )
    plain = [{**cue, "text": " ".join(word[0] for word in cue["words"])} for cue in cues]
    engine.subtitles(root / "tutorial.srt", plain)
    tell(0.95, "Kiểm tra và giải mã lại toàn bộ video")
    info = engine.probe(root / "tutorial.mp4")
    picture = next(stream for stream in info["streams"] if stream["codec_type"] == "video")
    length = float(info["format"]["duration"])
    look = KINDS[lesson["kind"]]
    wanted = tuple(value * (2 if lesson["quality"] == "4k" else 1) for value in look.size)
    if (
        (picture["width"], picture["height"]) != wanted
        # Ghép cảnh làm lệch mốc cuối dưới 1 ms nên nhịp trung bình không tròn; số khung thì phải đúng tuyệt đối.
        or picture["r_frame_rate"] != f"{FPS}/1"
        or int(picture["nb_frames"]) != round(edges[-1] * FPS)
        or abs(length - edges[-1]) > 0.1
    ):
        raise SystemExit("Video không đúng kích thước, số khung hình hoặc thời lượng.")
    engine.run([ffmpeg, "-v", "error", "-xerror", "-i", str(root / "tutorial.mp4"), "-f", "null", "-"])
    middle = edges[-2] / 2
    engine.run(
        [
            ffmpeg,
            "-v",
            "error",
            "-y",
            "-ss",
            f"{middle:.2f}",
            "-i",
            str(root / "tutorial.mp4"),
            "-frames:v",
            "1",
            str(root / "tutorial.jpg"),
        ]
    )
    report = {
        "duration_s": length,
        "width": wanted[0],
        "height": wanted[1],
        "kind": lesson["kind"],
        "captions": len(cues),
    }
    (root / "tutorial-report.json").write_text(json.dumps(report), encoding="utf-8")
    tell(1.0, "Xong")


if __name__ == "__main__":
    main()

"""Read text aloud with VieNeu-TTS v3 Turbo, or listen back with Whisper. Runs inside the private voice
runtime, started by voice.py.

One JSON request on stdin, one JSON object per finished job on stdout. The model is loaded once.
"""

import difflib
import json
import re
import sys
import time
import unicodedata
from collections.abc import Callable, Iterator
from contextlib import redirect_stdout
from typing import Any

RATE = 48_000
# Khoảng nghỉ giữa hai câu trong một đoạn đọc.
PAUSE = 0.32
LISTENER = "openai/whisper-large-v3-turbo"
# Cỡ ống và cấp áp đọc tên chữ cái rồi tới số.
CODES = {"DN": "đê en", "PN": "pê en"}
# Trả các dòng {"said", "of"} trong lúc làm và kết quả ở dòng cuối.
type Work = Callable[[dict[str, Any]], Iterator[dict[str, Any]]]


def readings(text: str, words: dict[str, str], lang: str | None) -> dict[str, str]:
    """How to say this one sentence: the dictionary, plus pipe sizes and units that a fixed list cannot cover."""
    # Không có quy tắc này thì “DN400” thành “đê nờ bốn không không”.
    sizes = re.findall(r"\b((DN|PN) ?(\d+))\b", text)
    found = {written: f"{CODES[code]} {size}" for written, code, size in sizes}
    # Từ điển chỉ khớp đơn vị đứng riêng, còn “5m3/h” viết liền số thì thành “mét khối trên hát”.
    units = "|".join(re.escape(unit) for unit in sorted(words, key=len, reverse=True) if "/" in unit)
    if units:
        joined = re.findall(rf"(?<![\w.,])(\d+(?:[.,]\d+)*)({units})(?!\w)", text)
        found |= {number + unit: f"{number} {words[unit]}" for number, unit in joined}
    found |= words
    if lang == "en":
        # “Ctrl+L” là “control L”. Quy tắc tiếng Việt đọc dấu cộng thành “cộng”.
        shortcuts = re.findall(r"\b[^\W_]+(?:\+[^\W_]+)+", text)
        found |= {keys: " ".join(words.get(key, key) for key in keys.split("+")) for keys in shortcuts}
    return found


def spoken(text: str, words: dict[str, str]) -> list[str]:
    """Words as they are said: “DN50” becomes “đê en năm mươi”, so text and transcript compare fairly."""
    from vieneu.v3turbo import normalize_to_chunks_v3_with_gaps

    said = " ".join(normalize_to_chunks_v3_with_gaps(text, max_chars=256, text_overrides=words)[0])
    return re.sub(r"[^\w\s]", " ", re.sub(r"<[^>]*>", " ", said).lower()).split()


# ---- Đọc ----


def reader(request: dict[str, Any], gpu: bool) -> Work:
    import numpy as np
    import soundfile
    from vieneu import Vieneu

    # ONNX là đường CPU của chính thư viện, không cần tới torch.
    model = Vieneu(backend="pytorch", device="cuda") if gpu else Vieneu(backend="onnx", device="cpu")

    def seed(value: int) -> None:
        np.random.seed(value)  # noqa: NPY002 - the ONNX engine draws from the global generator
        if gpu:
            import torch

            torch.manual_seed(value)

    def read(job: dict[str, Any]) -> Iterator[dict[str, Any]]:
        voice = {"ref_audio": job["sample"]} if job.get("sample") else {"voice": job.get("voice")}
        seed(job.get("seed", 7))
        parts: list[np.ndarray] = []
        marks = []
        at = 0
        for text in job["sentences"]:
            wave = np.asarray(
                model.infer(
                    text,
                    text_overrides=readings(text, request["words"], job.get("lang")),
                    apply_watermark=False,
                    **voice,
                ),
                np.float32,
            ).reshape(-1)
            if not wave.size or not np.isfinite(wave).all():
                raise RuntimeError(f"Model không trả âm thanh cho câu: {text}")
            if parts:
                parts.append(np.zeros(int(PAUSE * RATE), np.float32))
                at += parts[-1].size
            marks.append({"text": text, "start": round(at / RATE, 3), "duration": round(wave.size / RATE, 3)})
            parts.append(wave)
            at += wave.size
            yield {"said": len(marks), "of": len(job["sentences"])}
        joined = np.concatenate(parts)
        joined *= min(1.0, 0.98 / max(float(np.abs(joined).max()), 1e-6))
        soundfile.write(job["out"], joined, RATE, subtype="PCM_16")
        yield {"out": job["out"], "duration": round(at / RATE, 3), "sentences": marks}

    return read


# ---- Nghe lại ----

TONES = re.compile("[\u0300\u0301\u0303\u0309\u0323]")


def alike(word: str) -> str:
    """One key for one word, whatever the case, punctuation or tone placement: “xoá” and “xóa” are the same."""
    letters = unicodedata.normalize("NFD", re.sub(r"\W", "", unicodedata.normalize("NFC", word.lower())))
    return TONES.sub("", letters) + "".join(TONES.findall(letters))


def timed(text: str, heard: list[dict[str, Any]], length: float) -> list[dict[str, Any]]:
    """Give every written word a time. Words heard differently share the gap between their neighbours."""

    written = text.split()
    match = difflib.SequenceMatcher(
        None, [alike(word) for word in written], [alike(word["text"]) for word in heard], autojunk=False
    )
    times: list[tuple[float, float] | None] = [None] * len(written)
    for block in match.get_matching_blocks():
        for step in range(block.size):
            start, end = heard[block.b + step]["timestamp"]
            times[block.a + step] = (start, end if end is not None and end > start else start + 0.2)
    result = []
    index = 0
    while index < len(written):
        known = times[index]
        if known:
            result.append((written[index], *known))
            index += 1
            continue
        stop = index
        while stop < len(written) and times[stop] is None:
            stop += 1
        begin = result[-1][2] if result else 0.0
        after = times[stop] if stop < len(written) else None
        finish = max(after[0] if after else length, begin + 0.05)
        # Từ dài đọc lâu hơn, nên chia theo số chữ cái.
        letters = [len(word) + 1 for word in written[index:stop]]
        edges = [begin + (finish - begin) * sum(letters[:n]) / sum(letters) for n in range(len(letters) + 1)]
        result.extend(zip(written[index:stop], edges, edges[1:], strict=False))
        index = stop
    return [
        {"text": word, "start": round(start, 3), "duration": round(max(end - start, 0.05), 3)}
        for word, start, end in result
    ]


def listener(request: dict[str, Any], gpu: bool) -> Work:
    import soundfile
    import torch
    import torchaudio
    from transformers import AutoModelForSpeechSeq2Seq, AutoProcessor, pipeline

    kind = torch.float16 if gpu else torch.float32
    model = AutoModelForSpeechSeq2Seq.from_pretrained(LISTENER, dtype=kind, use_safetensors=True)
    processor = AutoProcessor.from_pretrained(LISTENER)
    hear = pipeline(
        "automatic-speech-recognition",
        model=model.to("cuda" if gpu else "cpu"),
        tokenizer=processor.tokenizer,
        feature_extractor=processor.feature_extractor,
        dtype=kind,
        device="cuda" if gpu else "cpu",
    )

    def listen(job: dict[str, Any]) -> Iterator[dict[str, Any]]:
        wave, rate = soundfile.read(job["wav"], dtype="float32")
        sound = torchaudio.functional.resample(torch.from_numpy(wave), rate, 16_000).numpy()
        heard = hear(
            {"raw": sound, "sampling_rate": 16_000},
            return_timestamps="word",
            generate_kwargs={"language": job["lang"]},
        )
        text = " ".join(job["text"].split())
        wanted, got = (
            [alike(word) for word in spoken(said, readings(said, request["words"], job["lang"]))]
            for said in (text, heard["text"])
        )
        same = difflib.SequenceMatcher(None, wanted, got, autojunk=False).get_matching_blocks()
        wrong = max(len(wanted), len(got)) - sum(block.size for block in same)
        yield {
            "heard": heard["text"].strip(),
            "errors": round(wrong / max(len(wanted), 1), 3),
            "words": timed(text, heard["chunks"], wave.size / rate),
        }

    return listen


def run(request: dict[str, Any]) -> Iterator[dict[str, Any]]:
    gpu = request["device"] == "gpu"
    if gpu:
        import torch

        # nvidia-smi có thể đọc VRAM ngay cả khi driver quá cũ cho bản CUDA đã cài.
        if not torch.cuda.is_available():
            yield {"cuda_unavailable": True}
            return
    start = time.perf_counter()
    work = (listener if request["task"] == "listen" else reader)(request, gpu)
    yield {"ready": request["task"], "seconds": round(time.perf_counter() - start, 2)}
    for job in request["jobs"]:
        start = time.perf_counter()
        for line in work(job):
            if "said" in line:
                yield {"job": job["id"], **line}
            else:
                yield {"id": job["id"], **line, "seconds": round(time.perf_counter() - start, 2)}
    if gpu:
        yield {"vram": round(torch.cuda.max_memory_reserved() / 2**20)}


def valid_job(job: Any, task: str) -> bool:
    if not isinstance(job, dict) or type(job.get("id")) not in (int, str):
        return False
    if task == "listen":
        return all(isinstance(job.get(key), str) and job[key] for key in ("wav", "text", "lang"))
    sentences = job.get("sentences")
    return (
        isinstance(job.get("out"), str)
        and bool(job["out"])
        and isinstance(sentences, list)
        and bool(sentences)
        and all(isinstance(sentence, str) for sentence in sentences)
        and type(job.get("seed", 7)) is int
    )


def main() -> None:
    try:
        request = json.loads(sys.stdin.buffer.read())
    except (ValueError, RecursionError):
        raise SystemExit("JSON giọng đọc không hợp lệ.") from None
    if (
        not isinstance(request, dict)
        or request.get("task") not in ("listen", "read")
        or request.get("device") not in ("cpu", "gpu")
        or not isinstance(request.get("words"), dict)
        or not isinstance(request.get("jobs"), list)
        or not all(valid_job(job, request["task"]) for job in request["jobs"])
    ):
        raise SystemExit("Yêu cầu giọng đọc không hợp lệ.")
    out = sys.stdout
    # Thư viện in thông báo ra stdout; chỉ JSON được đi trên luồng này.
    with redirect_stdout(sys.stderr):
        try:
            for line in run(request):
                print(json.dumps(line, ensure_ascii=False), file=out, flush=True)
        except Exception as error:  # noqa: BLE001 - reported to the caller as data
            problem = {"error": f"{type(error).__name__}: {error}"}
            print(json.dumps(problem, ensure_ascii=False), file=out, flush=True)
            raise SystemExit(1) from error


if __name__ == "__main__":
    main()

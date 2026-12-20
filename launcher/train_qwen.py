"""Fit a rank-4 output LoRA by exact full-batch gradients on constrained logits."""

import hashlib
from pathlib import Path
from struct import pack

import numpy as np

from launcher.qwen_data import TRAIN

OUTPUT = Path(".build/xmcp-select.gguf")


def string(s):
    b = s.encode()
    return pack("<Q", len(b)) + b


def export(path, a, b, ids, size):
    rank = a.shape[1]
    full = np.zeros((size, rank), dtype="<f2")
    full[ids] = b.T
    tensors = [("output.weight.lora_a", a.T.astype("<f2")), ("output.weight.lora_b", full)]
    header = pack("<4sIQQ", b"GGUF", 3, 2, 4)
    for k, v in [("general.type", "adapter"), ("general.architecture", "qwen35"), ("adapter.type", "lora")]:
        header += string(k) + pack("<I", 8) + string(v)
    header += string("adapter.lora.alpha") + pack("<If", 6, rank)
    data = b""
    for name, t in tensors:
        if not np.isfinite(t).all():
            raise ValueError("invalid weights")
        header += string(name) + pack("<IQQIQ", 2, t.shape[1], t.shape[0], 1, len(data))
        data += t.tobytes()
        data += bytes(-len(data) % 32)
    path.write_bytes(header + bytes(-len(header) % 32) + data)


def scores(logits, y):
    pred = logits.argmax(1)
    return int(sum((pred != y) & (pred != 4))), int(sum(pred != y))


def fit(h, z, y, n):
    # Optimize in standardized coordinates and fold the linear transform into A.
    scale = h[:n].std(0).clip(0.3)
    x = h / scale
    x = x - (x @ x[:n].mean(0))[:, None] * x[:n].mean(0) / (x[:n].mean(0) @ x[:n].mean(0))
    x /= np.sqrt(x.shape[1])
    a = np.random.default_rng(14).normal(0, 0.02, (x.shape[1], 4))
    b = np.zeros((4, 5))
    params = [a, b]
    m = [np.zeros_like(t) for t in params]
    v = [np.zeros_like(t) for t in params]
    best = None
    for step in range(1, 301):
        logits = z + x @ a @ b
        if step % 5 == 0:
            metric = (*scores(logits[n:], y[n:]), sum(scores(logits[:n], y[:n])))
            if best is None or metric < best[0]:
                best = metric, step, a.copy(), b.copy()
        prob = logits[:n] - logits[:n].max(1, keepdims=True)
        prob = np.exp(prob)
        prob /= prob.sum(1, keepdims=True)
        delta = (prob - np.eye(5)[y[:n]]) / n
        for j, g in enumerate([x[:n].T @ (delta @ b.T), (x[:n] @ a).T @ delta]):
            m[j] = 0.9 * m[j] + 0.1 * g
            v[j] = 0.999 * v[j] + 0.001 * g * g
            params[j] -= 0.035 * (m[j] / (1 - 0.9**step)) / (np.sqrt(v[j] / (1 - 0.999**step)) + 1e-8)
    _, step, a, b = best
    mean = (h[:n] / scale).mean(0)
    a = (a - np.outer(mean, mean @ a) / (mean @ mean)) / scale[:, None] / np.sqrt(len(mean))
    return a, b, step


def main():
    with np.load(".build/qwen_features.npz") as f:
        h, z, y = f["h"].astype(float), f["z"].astype(float), f["y"]
        n = len(TRAIN) * 8
        a, b, step = fit(h, z, y, n)
        new = z + h @ a.astype(np.float16) @ b.astype(np.float16)
        print("step", step)
        for name, part in [("train", slice(None, n)), ("dev", slice(n, None))]:
            for k, values in [("base", z), ("lora", new)]:
                print(name, k, "wrong source, total errors", scores(values[part], y[part]))
        export(OUTPUT, a, b, f["ids"], int(f["size"]))
        print(OUTPUT, hashlib.sha256(OUTPUT.read_bytes()).hexdigest())


if __name__ == "__main__":
    main()

"""Training only. Windows x64 llama.cpp b13527 ABI, see include/llama.h."""

import ctypes as c
import hashlib
import os

import numpy as np

from launcher.delegate import HEAD_SHA, ROOT

P, Int, S, F, B = c.c_void_p, c.c_int, c.c_char_p, c.c_float, c.c_bool


class Model(c.Structure):
    _fields_ = [
        ("devices", P),
        ("overrides", P),
        ("layers", Int),
        ("split", Int),
        ("load", Int),
        ("lazy", Int),
        ("gpu", Int),
        ("refs", P * 4),
        ("flags", B * 6),
    ]


class Context(c.Structure):
    _fields_ = [
        ("ctx", Int),
        ("batch", Int),
        ("ubatch", Int),
        ("params", Int * 8),
        ("pool", Int),
        ("rest", Int * 9),
        ("callbacks", P * 2),
        ("types", Int * 2),
        ("cache", c.c_size_t),
        ("share", F),
        ("abort", P * 2),
        ("embed", B),
        ("flags", B * 5),
        ("refs", P * 3),
    ]


class Batch(c.Structure):
    _fields_ = [("count", Int), ("refs", P * 5), ("outputs", P)]


def api(lib, name, ret, *args):
    fn = getattr(lib, name)
    fn.restype = ret
    fn.argtypes = args
    return fn


def check(path, digest):
    with path.open("rb") as f:
        if hashlib.file_digest(f, "sha256").hexdigest() != digest:
            raise ValueError(f"Unexpected training file: {path.name}")


class Qwen:
    def __init__(self, head=None):
        folder = ROOT / "vulkan"
        if os.name != "nt" or c.sizeof(Model) != 80 or c.sizeof(Context) != 176:
            raise RuntimeError("Requires x64 Windows")
        check(folder / "llama.dll", "64402baf253d1a83e1601136584086e7de4b32c60465c50ec47e71f004c7fcc0")
        model = ROOT / "qwen3.5-4b.gguf"
        if head:
            check(head, HEAD_SHA)
        check(model, "00fe7986ff5f6b463e62455821146049db6f9313603938a70800d1fb69ef11a4")
        self.folder = os.add_dll_directory(str(folder))
        self.lib = lib = c.CDLL(str(folder / "llama.dll"))
        gg = c.CDLL(str(folder / "ggml.dll"))
        base = c.CDLL(str(folder / "ggml-base.dll"))
        api(gg, "ggml_backend_load_all_from_path", None, S)(bytes(str(folder), "utf8"))
        api(lib, "llama_backend_init", None)()
        device = api(gg, "ggml_backend_dev_by_name", P, S)((ROOT / "device.txt").read_text().strip().encode())
        if not device or b"NVIDIA" not in api(base, "ggml_backend_dev_description", S, P)(device):
            raise RuntimeError("NVIDIA Vulkan device required")
        devices = (P * 2)(device, None)
        mp = api(lib, "llama_model_default_params", Model)()
        mp.devices = c.addressof(devices)
        mp.layers, mp.split, mp.gpu = 99, 0, 0
        self.model = api(lib, "llama_model_load_from_file", P, S, Model)(str(head or model).encode(), mp)
        if not self.model:
            raise RuntimeError("model load failed")
        cp = api(lib, "llama_context_default_params", Context)()
        cp.ctx, cp.batch, cp.ubatch, cp.pool, cp.embed = 1024, 512, 512, 0, True
        self.ctx = api(lib, "llama_init_from_model", P, P, Context)(self.model, cp)
        if not self.ctx:
            raise RuntimeError("context init failed")
        self.mem = api(lib, "llama_get_memory", P, P)(self.ctx)
        self.vocab = api(lib, "llama_model_get_vocab", P, P)(self.model)
        self.dim = api(lib, "llama_model_n_embd", Int, P)(self.model)
        self.size = api(lib, "llama_vocab_n_tokens", Int, P)(self.vocab)
        self.ids = [self.tokens(k)[0] for k in "ABCDX"]
        self.adapter = None

    def tokens(self, text):
        encoded = text.encode()
        arr = (Int * 512)()
        n = api(self.lib, "llama_tokenize", Int, P, S, Int, P, Int, B, B)(
            self.vocab, encoded, len(encoded), arr, 512, False, True
        )
        if not 0 < n <= 512:
            raise ValueError(n)
        return (Int * n)(*arr[:n])

    def encode(self, text):
        lib = self.lib
        tokens = self.tokens(text)
        api(lib, "llama_memory_clear", None, P, B)(self.mem, True)
        batch = api(lib, "llama_batch_get_one", Batch, P, Int)(tokens, len(tokens))
        out = (c.c_byte * len(tokens))()
        out[-1] = 1
        batch.outputs = c.addressof(out)
        if api(lib, "llama_decode", Int, P, Batch)(self.ctx, batch) != 0:
            raise RuntimeError("decode failed")

        def vec(key, size):
            ptr = api(lib, "llama_get_" + key + "_ith", c.POINTER(F), P, Int)(self.ctx, -1)
            if not ptr:
                raise RuntimeError(key)
            return np.ctypeslib.as_array(ptr, shape=(size,))

        return vec("embeddings", self.dim).copy(), vec("logits", self.size)[self.ids].copy()

    def attach(self, path):
        self.adapter = api(self.lib, "llama_adapter_lora_init", P, P, S)(self.model, str(path).encode())
        if not self.adapter:
            raise RuntimeError("adapter load failed")
        if api(self.lib, "llama_set_adapters_lora", Int, P, P, c.c_size_t, P)(
            self.ctx, (P * 1)(self.adapter), 1, (F * 1)(1.0)
        ):
            raise RuntimeError("adapter activation failed")

    def close(self):
        api(self.lib, "llama_free", None, P)(self.ctx)
        if self.adapter:
            api(self.lib, "llama_adapter_lora_free", None, P)(self.adapter)
        api(self.lib, "llama_model_free", None, P)(self.model)
        api(self.lib, "llama_backend_free", None)()


if __name__ == "__main__":
    from launcher.delegate import prompt

    q = Qwen()
    try:
        h, z = q.encode(prompt("select", "Câu hỏi: Công suất?\nDữ liệu trích dẫn:\nA. 5 kW\n"))
        print(q.dim, q.size, q.ids, h.shape, h.std(), z)
    finally:
        q.close()

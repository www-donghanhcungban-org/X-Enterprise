"""Cache only synthetic training and development features."""

from pathlib import Path

import numpy as np

from launcher import delegate, qwen_data
from launcher.qwen_native import Qwen


def main():
    model = Qwen()
    try:
        hs, zs, ys = [], [], []
        for i, (_, q, rows, answer) in enumerate(qwen_data.dataset()):
            h, z = model.encode(delegate.prompt("select", qwen_data.render(q, rows)))
            hs.append(h)
            zs.append(z)
            ys.append("ABCDX".index(answer))
            if i % 16 == 15:
                print(i + 1, flush=True)
        np.savez(Path(".build/qwen_features.npz"), h=hs, z=zs, y=ys, ids=model.ids, size=model.size)
    finally:
        model.close()


if __name__ == "__main__":
    main()

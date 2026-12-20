"""Install evaluated weights only, without replacing the base model."""

import shutil

from launcher.delegate import ADAPTER_SHA, HEAD_SHA, ROOT
from launcher.qwen_head import HEAD
from launcher.qwen_native import check
from launcher.train_qwen import OUTPUT


def main():
    for src, digest in [(HEAD, HEAD_SHA), (OUTPUT, ADAPTER_SHA)]:
        check(src, digest)
        dest = ROOT / src.name
        if not dest.exists():
            with src.open("rb") as f, dest.open("xb") as out:
                shutil.copyfileobj(f, out, 4 << 20)
        check(dest, digest)
        print("Verified", dest.name)


if __name__ == "__main__":
    main()

"""Cô lập kho Git của các bài kiểm với worktree đang chạy hook trước commit."""

import os

# Git trong hook truyền đường dẫn tuyệt đối cho tiến trình con. Khi đó git -C
# trong bài kiểm vẫn có thể ghi vào kho thật, kể cả khi khởi tạo kho bare.
# Chỉ bỏ thông tin định tuyến kho trong tiến trình test, giữ cấu hình và hook.
for _key in (
    "GIT_DIR",
    "GIT_COMMON_DIR",
    "GIT_WORK_TREE",
    "GIT_INDEX_FILE",
    "GIT_PREFIX",
    "GIT_IMPLICIT_WORK_TREE",
    "GIT_OBJECT_DIRECTORY",
    "GIT_ALTERNATE_OBJECT_DIRECTORIES",
    "GIT_SHALLOW_FILE",
    "GIT_GRAFT_FILE",
):
    os.environ.pop(_key, None)

"""Install the energy bar inside the Antigravity desktop window."""

import argparse
import json
import os
import struct
import sys
import tempfile
from pathlib import Path

WIDGET_DIR = Path(__file__).resolve().parent
sys.path.insert(0, str(WIDGET_DIR.parent))
from hakimi_theme_patch import find_asar, sha256_hex, unpack_asar, walk_entries

BEGIN = b"\n;/* ANTIGRAVITY_ENERGY_WIDGET_HOST_BEGIN */\n"
END = b"\n/* ANTIGRAVITY_ENERGY_WIDGET_HOST_END */\n"
PRELOAD_BEGIN = b"\n;/* ANTIGRAVITY_ENERGY_WIDGET_PRELOAD_BEGIN */\n"
PRELOAD_END = b"\n/* ANTIGRAVITY_ENERGY_WIDGET_PRELOAD_END */\n"


def replace_entry(archive: bytes, entry_path: str, code: bytes | None, begin: bytes, end: bytes) -> bytes:
    tree, payload = unpack_asar(archive)
    files = tree["files"]
    entry = tree
    for part in entry_path.split("/"):
        entry = entry["files"][part]
    start = int(entry["offset"])
    stop = start + entry["size"]
    original = payload[start:stop]
    if not original:
        raise ValueError(f"Electron 入口为空：{entry_path}")

    clean = original
    if begin in original or end in original:
        left, found_begin, tail = original.partition(begin)
        _, found_end, right = tail.partition(end)
        if not found_begin or not found_end or original.count(begin) != 1 or original.count(end) != 1:
            raise ValueError("检测到残缺的能量条组件标记")
        clean = left + right

    updated = clean if code is None else clean + begin + code + end
    if updated == original:
        return archive

    delta = len(updated) - len(original)
    for item in walk_entries(files):
        if item is entry:
            continue
        offset = int(item["offset"])
        if offset >= stop:
            item["offset"] = str(offset + delta)
        elif offset + item["size"] > start and item["size"] > 0:
            raise ValueError("ASAR 条目区间重叠")
    entry["size"] = len(updated)
    if integrity := entry.get("integrity"):
        block_size = integrity["blockSize"]
        if integrity.get("algorithm") != "SHA256" or block_size <= 0:
            raise ValueError("未知的 ASAR 条目完整性格式")
        integrity["hash"] = sha256_hex(updated)
        integrity["blocks"] = [
            sha256_hex(updated[i:i + block_size]) for i in range(0, len(updated), block_size)
        ]

    header = json.dumps(tree, ensure_ascii=False, separators=(",", ":")).encode("utf-8")
    padded = (len(header) + 3) & ~3
    prefix = struct.pack("<4I", 4, padded + 8, padded + 4, len(header))
    return prefix + header + bytes(padded - len(header)) + payload[:start] + updated + payload[stop:]


def transform_archive(archive: bytes, widget_dir: Path | None) -> bytes:
    tree, payload = unpack_asar(archive)
    entry = tree["files"]["package.json"]
    offset = int(entry["offset"])
    package = json.loads(payload[offset:offset + entry["size"]])
    if package.get("name") != "antigravity" or package.get("type") == "module" or package.get("main") not in (
        "dist/main.js", "./dist/main.js"
    ):
        raise ValueError("无法识别 Antigravity 的 Electron 入口")
    main_code = preload_code = None
    if widget_dir is not None:
        files = tree["files"]["dist"]["files"]
        def script(name: str) -> bytes:
            item = files[name]
            start = int(item["offset"])
            return payload[start:start + item["size"]]

        if b"function resolveLocalHubEntryUrl(" not in script("main.js") or any(
            symbol not in script(name)
            for name, symbol in (("utils.js", b"exports.getHubWindows"), ("utils.js", b"exports.getHubWebContents"),
                                 ("tray.js", b"exports.createTray"))
        ):
            raise ValueError("此版本缺少内嵌能量条所需的入口")
        main = (widget_dir / "embedded-main.cjs").read_text(encoding="utf-8")
        main_code = main.replace("__ENERGY_WIDGET_DIR__", json.dumps(str(widget_dir))).encode("utf-8")
        preload_code = (widget_dir / "embedded-preload.cjs").read_bytes()
    updated = replace_entry(archive, "dist/main.js", main_code, BEGIN, END)
    return replace_entry(updated, "dist/preload.js", preload_code, PRELOAD_BEGIN, PRELOAD_END)


def write_atomically(target: Path, data: bytes) -> None:
    with tempfile.NamedTemporaryFile(dir=target.parent, delete=False) as stream:
        temporary = Path(stream.name)
    try:
        temporary.write_bytes(data)
        if temporary.read_bytes() != data:
            raise OSError("写入校验失败")
        os.replace(temporary, target)
    finally:
        temporary.unlink(missing_ok=True)


def main() -> None:
    parser = argparse.ArgumentParser()
    parser.add_argument("action", choices=("install", "uninstall", "status", "dry-run"))
    parser.add_argument("antigravity", nargs="?")
    args = parser.parse_args()
    if os.name != "nt":
        parser.error("能量条宿主组件仅支持 Windows")

    target = find_asar(args.antigravity).resolve()
    before = target.read_bytes()
    clean = transform_archive(before, None)
    if args.action == "status":
        status = "已安装内嵌版" if PRELOAD_BEGIN in before else "已安装旧版" if clean != before else "未安装"
        print(f"能量条宿主组件：{status}")
        return

    updated = clean if args.action == "uninstall" else transform_archive(before, WIDGET_DIR)
    if args.action == "dry-run":
        if transform_archive(updated, WIDGET_DIR) != updated or unpack_asar(transform_archive(updated, None)) != unpack_asar(clean):
            raise ValueError("重复安装或还原校验未通过")
        print("宿主组件安装、重复安装及还原校验通过")
        return
    if updated == before:
        print("能量条宿主组件已是目标状态")
        return

    if target.read_bytes() != before:
        raise OSError("Antigravity 归档已改变，请在更新完成后重试")
    if args.action == "install" and before == clean:
        backup = target.with_suffix(".asar.energy-widget-bak")
        write_atomically(backup, before)
    write_atomically(target, updated)
    print("已安装能量条宿主组件" if args.action == "install" else "已移除能量条宿主组件")


if __name__ == "__main__":
    try:
        main()
    except (OSError, ValueError, KeyError) as error:
        sys.exit(f"能量条宿主组件操作失败：{error}")

"""Lightweight CSS-only desktop sticker size patch for Antigravity (hakimi-meme)."""
import hashlib
import json
import os
import struct
import sys
import tempfile
from pathlib import Path

BEGIN = b"\n// === HAKIMI_MEME_STICKER_CSS_START ===\n"
END = b"\n// === HAKIMI_MEME_STICKER_CSS_END ===\n"

STICKER_CSS = """/* hakimi-meme: compact 136x136 HD stickers in Antigravity chat */
[class~="group/media"]:has(> .border :is(
  img[alt^="hakimi-meme · "],
  [data-carousel-media-src*="/hakimi-meme/assets/sticker/" i],
  [data-carousel-media-src*="/hakimi-meme/data/images/" i],
  [data-carousel-media-src*="/plugin_data/hakimi-meme/images/" i],
  [data-carousel-media-src*="/HakimiStickers/stickers/" i],
  img[src*="/hakimi-meme/assets/sticker/" i],
  img[src*="/hakimi-meme/data/images/" i],
  img[src*="/plugin_data/hakimi-meme/images/" i],
  img[src*="/HakimiStickers/stickers/" i]
)) {
  display: inline-block !important;
  width: fit-content !important;
  max-width: min(136px, 100%) !important;
  vertical-align: middle;
  background: transparent !important;
  & > .border {
    width: fit-content !important;
    border: 0 !important;
    border-radius: 0 !important;
    background: transparent !important;
    padding: 0 !important;
    box-shadow: none !important;
  }
  & > .border div:has(> img) { width: fit-content !important; }
  & > .border img {
    display: block;
    width: auto !important;
    height: auto !important;
    max-width: min(136px, 100%) !important;
    max-height: 136px !important;
    object-fit: contain !important;
  }
  & > .italic { display: none !important; }
}
"""

INJECT_JS = (
    ";(() => {\n"
    "  if (window !== window.top || !['localhost','127.0.0.1','[::1]'].includes(location.hostname)) return;\n"
    "  const mount = () => {\n"
    "    if (document.getElementById('hakimi-meme-ai-images')) return;\n"
    "    const style = document.createElement('style');\n"
    "    style.id = 'hakimi-meme-ai-images';\n"
    f"    style.textContent = {json.dumps(STICKER_CSS, ensure_ascii=False)};\n"
    "    document.head.append(style);\n"
    "  };\n"
    "  if (document.head) mount(); else document.addEventListener('DOMContentLoaded', mount, {once: true});\n"
    "})();"
).encode("utf-8")


def sha256_hex(data: bytes) -> str:
    return hashlib.sha256(data).hexdigest()


def _resolve_asar(raw: str | Path | None) -> Path | None:
    if not raw:
        return None
    p = Path(str(raw).strip().strip('"').strip("'"))
    if p.is_file() and p.name.lower() == "app.asar":
        return p
    if p.is_file() and p.suffix.lower() == ".exe":
        cand = p.parent / "resources" / "app.asar"
        if cand.is_file():
            return cand
    if p.is_dir():
        for sub in (p / "resources" / "app.asar", p / "app.asar"):
            if sub.is_file():
                return sub
    return None


def _find_asar_registry() -> list[Path]:
    found = []
    if os.name != "nt":
        return found
    try:
        import winreg
        for hive, subkey in [
            (winreg.HKEY_CURRENT_USER, r"Software\Microsoft\Windows\CurrentVersion\Uninstall"),
            (winreg.HKEY_LOCAL_MACHINE, r"Software\Microsoft\Windows\CurrentVersion\Uninstall"),
            (winreg.HKEY_LOCAL_MACHINE, r"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"),
        ]:
            try:
                with winreg.OpenKey(hive, subkey) as key:
                    for i in range(winreg.QueryInfoKey(key)[0]):
                        try:
                            name = winreg.EnumKey(key, i)
                            with winreg.OpenKey(key, name) as sk:
                                try:
                                    disp, _ = winreg.QueryValueEx(sk, "DisplayName")
                                except OSError:
                                    disp = name
                                if "antigravity" not in str(disp).lower():
                                    continue
                                for vn in ("InstallLocation", "DisplayIcon"):
                                    try:
                                        val, _ = winreg.QueryValueEx(sk, vn)
                                        c = _resolve_asar(str(val).split(",")[0])
                                        if c and c not in found:
                                            found.append(c)
                                    except OSError:
                                        pass
                        except OSError:
                            continue
            except OSError:
                continue
    except Exception:
        pass
    return found


def find_asar(explicit: str | None = None) -> Path:
    if explicit:
        c = _resolve_asar(explicit)
        if c:
            return c
        raise FileNotFoundError(f"指定的路径下未找到 app.asar：{explicit}")

    env_path = os.environ.get("ANTIGRAVITY_ASAR")
    if env_path:
        c = _resolve_asar(env_path)
        if c:
            return c

    for p in [
        Path(os.environ.get("LOCALAPPDATA", "")) / "Programs/antigravity/resources/app.asar",
        Path(os.environ.get("LOCALAPPDATA", "")) / "Programs/Antigravity/resources/app.asar",
        Path(os.environ.get("ProgramFiles", "")) / "Antigravity/resources/app.asar",
        Path(os.environ.get("ProgramFiles(x86)", "")) / "Antigravity/resources/app.asar",
        Path("/Applications/Antigravity.app/Contents/Resources/app.asar"),
    ]:
        if p and p.is_file():
            return p
    for p in _find_asar_registry():
        if p.is_file():
            return p
    raise FileNotFoundError(
        "未自动找到 Antigravity 的 resources/app.asar，请把 Antigravity.exe 或 app.asar 拖到 bat 上运行。"
    )


def walk_entries(files: dict):
    for entry in files.values():
        if "files" in entry:
            yield from walk_entries(entry["files"])
        elif "offset" in entry:
            yield entry


def unpack_asar(archive: bytes):
    marker, header_size, padded, length = struct.unpack_from("<4I", archive)
    if marker != 4 or padded + 4 != header_size or not (16 + length <= 8 + header_size <= len(archive)):
        raise ValueError("无法识别 ASAR 文件头")
    tree = json.loads(archive[16 : 16 + length])
    return tree, archive[8 + header_size :]


def patch_preload(old: bytes, installing: bool) -> bytes:
    if BEGIN in old or END in old:
        if old.count(BEGIN) != 1 or old.count(END) != 1:
            raise ValueError("检测到不完整的旧样式补丁标记")
        left, _, tail = old.partition(BEGIN)
        _, match, right = tail.partition(END)
        if not match:
            raise ValueError("检测到不匹配的旧样式补丁标记")
        clean = left + right
    else:
        clean = old
    return (clean + BEGIN + INJECT_JS + END) if installing else clean


def transform_asar(archive: bytes, action: str) -> bytes:
    if action not in ("install", "uninstall", "status"):
        raise ValueError("用法: desktop_css.py [install|uninstall|status] [app.asar路径]")
    tree, payload = unpack_asar(archive)
    files = tree["files"]

    def read_entry(entry):
        off = int(entry["offset"])
        return payload[off : off + entry["size"]]

    pkg = json.loads(read_entry(files["package.json"]))
    if pkg.get("name") != "antigravity":
        raise ValueError(f"目标 app.asar 不是 Antigravity（name={pkg.get('name')}）")

    pre = files["dist"]["files"]["preload.js"]
    orig_pre = read_entry(pre)
    if action == "status":
        installed = (BEGIN in orig_pre and END in orig_pre)
        print("状态：", "已安装纯缩小补丁" if installed else "未安装（原版）")
        return archive

    new_pre = patch_preload(orig_pre, installing=(action == "install"))
    if new_pre == orig_pre:
        return archive

    start = int(pre["offset"])
    stop = start + pre["size"]
    delta = len(new_pre) - (stop - start)
    new_payload = payload[:start] + new_pre + payload[stop:]

    for entry in walk_entries(files):
        e_start = int(entry["offset"])
        e_stop = e_start + entry["size"]
        if e_start >= stop:
            entry["offset"] = str(e_start + delta)
        elif e_start < stop and e_stop > start and entry is not pre:
            raise ValueError("ASAR 条目区间重叠")

    if "integrity" in pre:
        info = pre["integrity"]
        block = info["blockSize"]
        if info.get("algorithm") != "SHA256" or block <= 0:
            raise ValueError("未知的 ASAR integrity 算法")
        info["hash"] = sha256_hex(new_pre)
        info["blocks"] = [sha256_hex(new_pre[i : i + block]) for i in range(0, len(new_pre), block)]
    pre["size"] = len(new_pre)

    header = json.dumps(tree, ensure_ascii=False, separators=(",", ":")).encode("utf-8")
    pad = (len(header) + 3) & ~3
    return struct.pack("<4I", 4, pad + 8, pad + 4, len(header)) + header + bytes(pad - len(header)) + new_payload


def main():
    action = sys.argv[1].lower() if len(sys.argv) > 1 else "install"
    explicit = sys.argv[2] if len(sys.argv) > 2 else None
    if action not in ("install", "uninstall", "status", "dry-run"):
        explicit = sys.argv[1]
        action = "install"
    target = find_asar(explicit)
    print(f"目标客户端：{target}")
    before = target.read_bytes()
    if action == "status":
        transform_asar(before, "status")
        return
    if action == "dry-run":
        installed = transform_asar(before, "install")
        reinstalled = transform_asar(installed, "install")
        assert reinstalled == installed, "重复安装非幂等！"
        restored = transform_asar(installed, "uninstall")
        orig_clean = transform_asar(before, "uninstall")
        assert restored == orig_clean, "卸载后未能逐字节还原！"
        print("DRY-RUN 全部校验通过（幂等 + 无损还原 PASS）")
        return

    after = transform_asar(before, action)
    if before == after:
        print("已是目标状态，无需重复写入。")
        return

    backup = target.with_suffix(".asar.hakimi-bak")
    if action == "install" and (not backup.exists() or (BEGIN not in before and b"HAKIMI_THEME_SKIN_START" not in before)):
        backup.write_bytes(before)
        print(f"已自动备份当前版本原版到：{backup}")

    with tempfile.NamedTemporaryFile(dir=target.parent, delete=False) as f:
        tmp = Path(f.name)
    try:
        tmp.write_bytes(after)
        if tmp.read_bytes() != after or transform_asar(after, action) != after:
            raise ValueError("写入校验失败，已中止")
        os.replace(tmp, target)
    finally:
        tmp.unlink(missing_ok=True)

    if action == "install":
        print("已安装完成！重新打开 Antigravity 即可看到 136x136 精致小贴图。")
    else:
        print("已无损还原为原版！重新打开 Antigravity 生效。")


if __name__ == "__main__":
    try:
        main()
    except PermissionError as e:
        sys.exit(f"写入失败（文件被占用）：请先完全退出 Antigravity 再双击运行！\n详情：{e}")
    except Exception as e:
        sys.exit(f"操作未执行：{e}")

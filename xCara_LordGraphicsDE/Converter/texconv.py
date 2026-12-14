"""Optional BC7 step: writes atlas.dds next to every atlas.png / atlas_m.png that was built.

The plugin (ground, trees) and APIShared (packages, from its DDS support on) load such a DDS through the Script Extender
(TextureExtensions.LoadDds) instead of the PNG: a quarter of the video memory, and the atlases load faster. Older
APIShared versions ignore the DDS of the packages and keep using the PNG. Format the loader expects: BC7_UNORM, one mip level, rows from bottom to top
(-vflip), alpha unchanged.

texconv is Microsoft's command line tool from DirectXTex (MIT licence, https://github.com/microsoft/DirectXTex). It is
not shipped with the mod: on first use it is downloaded from the fixed release below and checked against its SHA-256.
"""
import hashlib
import os
import subprocess
import sys
import time
import urllib.request

RELEASE = "may2026"
URL = f"https://github.com/microsoft/DirectXTex/releases/download/{RELEASE}/texconv.exe"
SHA256 = "dcfdec10244e02cf5037fba089c55fb7e1326b1c8181742d77d15fa5cb5eef06"
SIZE_KB = 944


def _sha256(path):
    h = hashlib.sha256()
    with open(path, "rb") as f:
        for block in iter(lambda: f.read(1 << 20), b""):
            h.update(block)
    return h.hexdigest()


def _download(folder):
    os.makedirs(folder, exist_ok=True)
    target = os.path.join(folder, "texconv.exe")
    part = target + ".part"
    print(f"  downloading texconv ({RELEASE}, {SIZE_KB} KB) from {URL}", flush=True)
    with urllib.request.urlopen(URL, timeout=60) as r, open(part, "wb") as f:
        f.write(r.read())
    if _sha256(part) != SHA256:
        os.remove(part)
        raise RuntimeError("the downloaded texconv.exe does not have the expected SHA-256; it was deleted")
    os.replace(part, target)
    with open(os.path.join(folder, "texconv.txt"), "w", encoding="utf-8") as f:
        f.write(f"texconv.exe {RELEASE} from {URL}\nSHA-256 {SHA256}\n"
                "Microsoft DirectXTex, MIT licence: https://github.com/microsoft/DirectXTex/blob/main/LICENSE\n")
    return target


def find(mode, given, folder):
    """Path of texconv.exe or None. mode: ask, yes or no."""
    if mode == "no":
        return None
    if given:
        if not os.path.isfile(given):
            sys.exit(f"texconv not found: {given}")
        return given
    own = os.path.join(folder, "texconv.exe")
    if os.path.isfile(own):
        if _sha256(own) == SHA256:
            return own
        print(f"  {own} is not the expected release; it is downloaded again.")
    if sys.platform != "win32":
        print("  BC7 skipped: texconv runs on Windows only (the PNG files are used).")
        return None
    if mode == "ask":
        if not sys.stdin or not sys.stdin.isatty():
            print("  BC7 skipped (no question possible; use --bc7 yes).")
            return None
        print("\nThe graphics can also be stored as BC7 textures (a quarter of the video memory). For that the")
        print(f"converter downloads texconv.exe from Microsoft DirectXTex (MIT licence, {SIZE_KB} KB) into Converter\\tools.")
        print("Die Grafiken können zusätzlich als BC7-Texturen gespeichert werden (ein Viertel des")
        print("Grafikspeichers). Dafür lädt der Umwandler texconv.exe von Microsoft DirectXTex (MIT-Lizenz) nach Converter\\tools.")
        answer = input("Download texconv? / texconv laden? [Y/n] ").strip().lower()
        if answer not in ("", "y", "yes", "j", "ja"):
            print("  BC7 skipped (the PNG files are used).")
            return None
    try:
        return _download(folder)
    except Exception as e:  # no network, blocked download: the PNG files still work
        print(f"  BC7 skipped, texconv could not be downloaded: {e}")
        return None


def compress(folders, mode, given, tools_folder):
    exe = find(mode, given, tools_folder)
    if exe is None:
        for folder in folders:  # no stale DDS next to new PNG files
            for root, _, files in os.walk(folder):
                for name in files:
                    if name in ("atlas.dds", "atlas_m.dds"):
                        os.remove(os.path.join(root, name))
        return
    print("BC7 ...", flush=True)
    start, count, size = time.time(), 0, 0
    for folder in folders:
        for root, _, files in os.walk(folder):
            for name in ("atlas.png", "atlas_m.png"):
                if name not in files:
                    continue
                png = os.path.join(root, name)
                result = subprocess.run([exe, "-nologo", "-y", "-f", "BC7_UNORM", "-m", "1", "-vflip", "-o", root, png],
                                        stdout=subprocess.DEVNULL, stderr=subprocess.PIPE, text=True)
                dds = os.path.splitext(png)[0] + ".dds"
                if result.returncode != 0 or not os.path.isfile(dds):
                    sys.exit(f"texconv failed for {png}: {result.stderr.strip()}")
                count += 1
                size += os.path.getsize(dds)
    print(f"  {count} atlases as BC7 in {time.time() - start:.0f} s, {size / 2**20:.0f} MB", flush=True)

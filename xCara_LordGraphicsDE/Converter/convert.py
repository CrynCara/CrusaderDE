"""Builds the graphics packages of xCara_LordGraphicsDE from your own game installations.

  python convert.py [--crusader FOLDER] [--stronghold FOLDER] [--output FOLDER] [--only buildings units ground trees]
                    [--bc7 ask|yes|no] [--texconv FILE] [--cactus FOLDER] [--legacy-positions]

Game folders are found through Steam. With no arguments, an interactive run asks for any missing game folders.
The game files are only read. The packages are written
into the output folder (the mod's LordVariantPackages folder), the ground steps and trees into the folders Ground and
Trees next to it. The results contain Firefly artwork: for private use only, do not redistribute them.
"""
import argparse
import json
import os
import re
import shutil
import sys
import time

sys.dont_write_bytecode = True
HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)

import numpy as np  # noqa: E402
from PIL import Image, ImageCms  # noqa: E402

import palisade_art  # noqa: E402
import surroundings  # noqa: E402
import texconv  # noqa: E402
from gamefiles import Game  # noqa: E402

CRUSADER_APP, STRONGHOLD_APP = "3024040", "2140020"
MOD_DLL = "xCara_LordGraphicsDE.dll"
ATLAS_WIDTH, ATLAS_LIMIT = 4096, 16384
PACKAGES = {
    "Stronghold_Buildings": {"lordGraphicsTypes": [0, 4], "cultures": ["European"], "includeHumans": True,
                             "description": "Stronghold buildings for European lords"},
    "Stronghold_Units": {"lordGraphicsTypes": [0, 4], "cultures": ["European"], "includeHumans": True,
                         "description": "Stronghold units for European lords"},
}
PARTS = {"buildings": "Stronghold_Buildings", "units": "Stronghold_Units", "ground": "Ground", "trees": "Trees"}
NEEDED_MB = {"buildings": 220, "units": 520, "ground": 200, "trees": 60}
OLD_GROUND = "Stronghold_Ground"  # the ground package of 0.1.x, replaced by the folder Ground
CACTUS = os.path.join(HERE, "data", "cactus")


def data_file(name):
    with open(os.path.join(HERE, "data", name), encoding="utf-8") as f:
        return json.load(f)


def numbers(text):
    result = []
    for part in text.split(","):
        a, _, b = part.partition("-")
        result += range(int(a), int(b or a) + 1)
    return result


# ------------------------------------------------------------------------------------------------ finding the games
def steam_folders():
    roots = []
    try:
        import winreg
        for hive, key, value in ((winreg.HKEY_CURRENT_USER, r"Software\Valve\Steam", "SteamPath"),
                                 (winreg.HKEY_LOCAL_MACHINE, r"SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath")):
            try:
                with winreg.OpenKey(hive, key) as k:
                    roots.append(winreg.QueryValueEx(k, value)[0])
            except OSError:
                pass
    except ImportError:
        pass
    roots += [os.path.join(os.environ.get("ProgramFiles(x86)", r"C:\Program Files (x86)"), "Steam"),
              os.path.expanduser("~/.steam/steam"), os.path.expanduser("~/.local/share/Steam")]
    libraries = []
    for root in roots:
        vdf = os.path.join(root, "steamapps", "libraryfolders.vdf")
        if os.path.isfile(vdf):
            with open(vdf, encoding="utf-8", errors="replace") as f:
                libraries += [p.replace("\\\\", "\\") for p in re.findall(r'"path"\s+"([^"]+)"', f.read())]
        libraries.append(root)
    seen, result = set(), []
    for path in libraries:
        key = os.path.normcase(os.path.abspath(path))
        if key not in seen and os.path.isdir(path):
            seen.add(key)
            result.append(path)
    return result


def available_game(folder):
    try:
        return data_folder(folder) is not None
    except OSError:
        # A library may be locked or go offline while we are searching.
        return False


def find_game(app):
    for library in steam_folders():
        manifest = os.path.join(library, "steamapps", f"appmanifest_{app}.acf")
        if os.path.isfile(manifest):
            with open(manifest, encoding="utf-8", errors="replace") as f:
                m = re.search(r'"installdir"\s+"([^"]+)"', f.read())
            if m:
                folder = os.path.join(library, "steamapps", "common", m[1])
                # A moved install may leave a manifest and an empty folder in the old library.
                if available_game(folder):
                    return folder
    return None


def data_folder(game):
    """The Unity data folder (…_Data) of a game folder; the data folder itself is accepted too."""
    if os.path.isfile(os.path.join(game, "resources.assets")):
        return game
    for name in sorted(os.listdir(game)) if os.path.isdir(game) else []:
        if name.endswith("_Data") and os.path.isfile(os.path.join(game, name, "resources.assets")):
            return os.path.join(game, name)
    return None


def game_folder(app, supplied, title, option):
    folder = supplied or find_game(app)
    if folder and available_game(folder):
        return folder
    # Only a no-argument launch at a terminal may wait for someone to paste a path.
    if len(sys.argv) != 1 or sys.stdin is None or not sys.stdin.isatty():
        sys.exit(f'{title} not found. Use {option} "<game folder>".')
    print(f"{title} not found / nicht gefunden.")
    while True:
        try:
            folder = input("Paste game folder (Enter cancels) / Spielordner einfügen (Enter bricht ab): ").strip()
        except (EOFError, KeyboardInterrupt):
            folder = ""
        if len(folder) >= 2 and folder[0] == folder[-1] == '"':
            folder = folder[1:-1]
        if not folder:
            sys.exit("Cancelled / Abgebrochen.")
        if available_game(folder):
            return folder
        print("Game data missing. Try again. / Spieldaten fehlen. Bitte erneut versuchen.")


def find_output(crusader):
    parent = os.path.dirname(HERE)
    if os.path.isfile(os.path.join(parent, MOD_DLL)):
        return os.path.join(parent, "LordVariantPackages")
    plugins = os.path.join(crusader, "BepInEx", "plugins")
    for root, _, files in os.walk(plugins):
        if MOD_DLL in files:
            return os.path.join(root, "LordVariantPackages")
    return None


# ------------------------------------------------------------------------------------------------ atlas building
def bleed(image, steps=4):
    """Continues the colour into transparent pixels (alpha stays 0) so that texture filtering draws no dark fringes."""
    a = np.asarray(image).copy()
    rgb = a[..., :3].astype(np.int32)
    done = a[..., 3] > 0
    for _ in range(steps):
        total = np.zeros_like(rgb)
        count = np.zeros(done.shape, dtype=np.int32)
        for dy, dx in ((0, 1), (0, -1), (1, 0), (-1, 0)):
            s = np.roll(np.roll(done, dy, 0), dx, 1)
            total += np.roll(np.roll(rgb, dy, 0), dx, 1) * s[..., None]
            count += s
        new = (~done) & (count > 0)
        if not new.any():
            break
        rgb[new] = total[new] // count[new][:, None]
        done = done | new
    a[..., :3] = rgb.astype(np.uint8)
    return Image.fromarray(a, "RGBA")


def write_atlas(folder, entries):
    """entries: [(name, image, mask or None, (pivot_x, pivot_y))] -> atlas.png, atlas_m.png, atlas.json"""
    entries = sorted(entries, key=lambda e: -e[1].height)
    width = ATLAS_WIDTH
    while True:
        x = y = row = 0
        places = []
        for e in entries:
            if x + e[1].width > width:
                x, y, row = 0, y + row + 2, 0
            places.append((e, x, y))
            x += e[1].width + 2
            row = max(row, e[1].height)
        height = y + row
        if height <= ATLAS_LIMIT or width >= ATLAS_LIMIT:
            break
        width *= 2
    height += (-height) % 4
    with_mask = any(e[2] is not None for e in entries)
    atlas = Image.new("RGBA", (width, height), (0, 0, 0, 0))
    mask = Image.new("RGBA", (width, height), (0, 0, 0, 0)) if with_mask else None
    frames = []
    for (name, image, m, pivot), px, py in places:
        atlas.paste(image, (px, py))
        if m is not None:
            mask.paste(m, (px, py))
        frames.append({"name": name, "rect": {"x": px, "y": height - py - image.height, "w": image.width, "h": image.height},
                       "pivot": {"x": pivot[0], "y": pivot[1]}})
    os.makedirs(folder, exist_ok=True)
    for stale in ("atlas.dds", "atlas_m.dds"):  # APIShared prefers a DDS: never leave an old one next to a new PNG
        if os.path.isfile(os.path.join(folder, stale)):
            os.remove(os.path.join(folder, stale))
    atlas.save(os.path.join(folder, "atlas.png"))
    mask_path = os.path.join(folder, "atlas_m.png")
    if mask is not None:
        mask.save(mask_path)
    elif os.path.isfile(mask_path):
        os.remove(mask_path)
    with open(os.path.join(folder, "atlas.json"), "w", encoding="utf-8") as f:
        json.dump({"pixelsPerUnit": 64, "material": "Auto", "frames": sorted(frames, key=lambda fr: fr["name"])}, f, indent=0)
    return len(frames)


class Report:
    def __init__(self):
        self.missing = []

    def need(self, game_name, group, wanted, loaded):
        lost = [n for n in wanted if n not in loaded]
        if lost:
            self.missing.append(f"{game_name} {group}: {len(lost)} images not found (first: {lost[:5]})")
        return [n for n in wanted if n in loaded]


def frame_name(group, nr, dash):
    return f"{group}-{nr}" if dash else f"{group} {nr:03d}"


def plain_entries(sh, group, info, report):
    wanted = numbers(info["frames"])
    sprites = sh.load(group, wanted)
    return [(frame_name(group, n, info["dash"]), bleed(sprites[n].image), sprites[n].mask, sprites[n].pivot)
            for n in report.need("Stronghold", group, wanted, sprites)]


# ------------------------------------------------------------------------------------------------ corrections
_SRGB = ImageCms.createProfile("sRGB")
_LAB = ImageCms.createProfile("LAB")
_TO_LAB = ImageCms.buildTransformFromOpenProfiles(_SRGB, _LAB, "RGB", "LAB")
_TO_RGB = ImageCms.buildTransformFromOpenProfiles(_LAB, _SRGB, "LAB", "RGB")


def to_lab(image):
    a = np.asarray(ImageCms.applyTransform(image.convert("RGB"), _TO_LAB)).astype(np.int16)
    a[..., 1:] = (a[..., 1:] + 128) % 256 - 128
    return a.astype(np.float32)


def from_lab(lab):
    lab = np.round(lab).astype(np.int16)
    lab[..., 0] = np.clip(lab[..., 0], 0, 255)
    lab[..., 1:] = np.clip(lab[..., 1:], -128, 127) % 256
    return ImageCms.applyTransform(Image.fromarray(lab.astype(np.uint8), "LAB"), _TO_RGB)


def lab_statistics(images):
    values = np.concatenate([to_lab(i)[np.asarray(i)[..., 3] > 200] for i in images])
    return values.mean(axis=0), values.std(axis=0) + 1e-3


def stone_colours(sh, sc):
    """Colour statistics of Crusader sandstone and Stronghold rubble stone (wall images 1-33 of both games)."""
    sand = [o.read().image.convert("RGBA") for n, o in sc.sprites["tile_walls"].items() if n <= 33]  # file order
    stone = sh.load("tile_walls", range(1, 34), masks=False)
    return lab_statistics(sand), lab_statistics([stone[n].image for n in sorted(stone)])


def recolour(image, statistics, amount=1.0):
    """Sandstone -> rubble stone. Only clearly yellow pixels change, wood and metal stay."""
    (mean_sc, std_sc), (mean_sh, std_sh) = statistics
    lab = to_lab(image)
    d = np.sqrt(((lab[..., 1] - mean_sc[1]) / std_sc[1]) ** 2 + ((lab[..., 2] - mean_sc[2]) / std_sc[2]) ** 2)
    yellow = 1 / (1 + np.exp(-(lab[..., 2] - 21.5) / 1.5))
    weight = (np.exp(-0.5 * (d / 1.5) ** 2) * yellow)[..., None] * amount
    moved = (lab - mean_sc) / std_sc * std_sh + mean_sh
    out = from_lab(lab * (1 - weight) + moved * weight).convert("RGBA")
    out.putalpha(image.getchannel("A"))
    return out


def castle_covers(entries, sh, sc, fix, report):
    """anim_castle: moved covers, the wooden keep palisade and recoloured Crusader covers without a Stronghold partner."""
    moved = {int(k): v for k, v in fix["pivot"].items()}
    entries = [(name, img, mask, tuple(moved[n]) if (n := int(name.split()[-1])) in moved else piv)
               for name, img, mask, piv in entries]
    taken = {int(k): v for k, v in fix["from_stronghold"].items()}
    sources = sh.load("anim_castle", sorted({v["source"] for v in taken.values()}), masks=False)
    for nr, v in taken.items():
        if v["source"] not in sources:
            report.missing.append(f"Stronghold anim_castle {v['source']} (cover {nr})")
            continue
        image = bleed(sources[v["source"]].image)
        if str(nr) in fix["crop"]:
            image = image.crop(tuple(fix["crop"][str(nr)]))
        entries.append((frame_name("anim_castle", nr, False), image, None, tuple(v["pivot"])))
    wanted = fix["recolor"] + fix["keep_colour"]
    covers = sc.load("anim_castle", wanted, masks=False)
    statistics = stone_colours(sh, sc)
    for nr in report.need("Crusader", "anim_castle", wanted, covers):
        amount = 0.0 if nr in fix["keep_colour"] else 1.0
        entries.append((frame_name("anim_castle", nr, False), bleed(recolour(covers[nr].image, statistics, amount)), None,
                        covers[nr].pivot))
    return entries


def palisade_walls(sh, log_ends, report):
    """tile_walls 1064-1104: the images of the wooden palisade used by the plugin on low walls."""
    wanted = list(range(64, 81))
    src = sh.load("tile_walls", wanted, masks=False)
    if len(report.need("Stronghold", "tile_walls", wanted, src)) != len(wanted):
        return [], {}
    img = {n: bleed(src[n].image) for n in wanted}
    out = {}
    for k in range(8):
        n = 1064 + k
        # plank wall with log ends on top
        out[n] = (palisade_art.wall_strip(img[64 + k], np.random.default_rng(n + 7), log_ends.get(str(n))), src[64 + k].pivot)
        # walkway above it: empty, the wall strip already shows the log ends
        out[1073 + k] = (Image.new("RGBA", (4, 4), (0, 0, 0, 0)), src[73 + k].pivot)
        # low crenels: plain strip, pointed stakes, and the strip with its upper part cut away
        out[1081 + k] = (img[64 + k], src[64 + k].pivot)
        out[1089 + k] = (img[73 + k], src[73 + k].pivot)
        cut = np.asarray(img[64 + k]).copy()
        cut[:140, :, 3] = 0
        out[1097 + k] = (Image.fromarray(cut, "RGBA"), src[64 + k].pivot)
    out[1072] = (img[72], src[72].pivot)
    return [(frame_name("tile_walls", n, False), out[n][0], None, out[n][1]) for n in sorted(out)], out


def palisade_fill_pieces(sh, sc, walls, report):
    """anim_castle 2046-2121 / 3049-3121: corner pieces between low walls (shape of Crusader, wood of Stronghold)."""
    wanted = list(range(46, 49)) + list(range(49, 77)) + list(range(94, 122))
    shapes = sc.load("anim_castle", wanted, masks=False)
    wanted = report.need("Crusader", "anim_castle", wanted, shapes)
    wood = sh.load("tile_walls", [64], masks=False)
    if 64 not in wood or not walls:
        return []
    texture = np.asarray(bleed(wood[64].image))
    tile = palisade_art.walkway_tile(0)
    entries = []
    for n in wanted:
        shape = shapes[n]
        if n < 49:
            entries.append((frame_name("anim_castle", 2000 + n, False), palisade_art.textured_like(shape.image, tile), None,
                            shape.pivot))
            continue
        alpha = np.asarray(shape.image)[..., 3]
        h, w = alpha.shape
        if h > 508 or w != texture.shape[1]:
            report.missing.append(f"Crusader anim_castle {n}: unexpected size {w}x{h}")
            continue
        column = texture[508 - h:508].copy()
        column[..., 3] = np.where(alpha > 0, 255, 0)
        column = Image.fromarray(column, "RGBA")
        entries.append((frame_name("anim_castle", 2000 + n, False),
                        palisade_art.fill_piece(column, np.random.default_rng(2000 + n)), None, shape.pivot))
        # next to low crenels: the same column with pointed stakes on top
        stakes, pivot = walls[1089 + (3000 + n) % 8]
        anchor = int(round((1 - pivot[1]) * stakes.height))
        tall = Image.new("RGBA", (column.width, column.height + anchor), (0, 0, 0, 0))
        tall.alpha_composite(column, (0, anchor))
        crown = stakes.crop((0, 0, stakes.width, min(stakes.height, anchor + column.height)))
        tall.alpha_composite(crown, (int(round(column.width / 2 - pivot[0] * stakes.width)), 0))
        entries.append((frame_name("anim_castle", 3000 + n, False), tall, None, shape.pivot))
    return entries


def build_stronghold(part, sh, sc, output, report):
    package = PARTS[part]
    groups = data_file("frames.json")[package]
    fixes = data_file("corrections.json")
    log_ends = data_file("palisade_log_ends.json")
    folder = os.path.join(output, package)
    marker = os.path.join(folder, "package.json")
    if os.path.isfile(marker):  # the package becomes active again only when it is complete
        os.remove(marker)
    walls = {}
    for i, group in enumerate(sorted(groups, key=lambda g: (g != "tile_walls", g)), 1):
        entries = plain_entries(sh, group, groups[group], report)
        if package == "Stronghold_Buildings":
            if group == "tile_walls":
                extra, walls = palisade_walls(sh, log_ends, report)
                entries += extra
            elif group == "anim_castle":
                entries = castle_covers(entries, sh, sc, fixes["anim_castle"], report)
                entries += palisade_fill_pieces(sh, sc, walls, report)
            elif group in fixes["alias"]:  # house variants Stronghold does not have
                pairs = {int(k): v for k, v in fixes["alias"][group].items()}
                src = sh.load(group, sorted(set(pairs.values())), masks=False)
                entries += [(frame_name(group, t, groups[group]["dash"]), bleed(src[s].image), None, src[s].pivot)
                            for t, s in pairs.items() if s in src]
            if group in fixes["recolored_crusader"]:  # a Crusader-only building in Stronghold's stone colour
                wanted = fixes["recolored_crusader"][group]
                own = sc.load(group, wanted, masks=False)
                statistics = stone_colours(sh, sc)
                entries += [(frame_name(group, n, groups[group]["dash"]), bleed(recolour(own[n].image, statistics)), None,
                             own[n].pivot) for n in report.need("Crusader", group, wanted, own)]
            if group in fixes["pixel_shift"]:
                dx, dy = fixes["pixel_shift"][group]
                entries = [(n, im, m, (round(p[0] + dx / im.width, 6), round(p[1] + dy / im.height, 6)))
                           for n, im, m, p in entries]
        count = write_atlas(os.path.join(folder, group), entries)
        print(f"  {i:2d}/{len(groups)} {group}: {count} images", flush=True)
        sh.release()
    with open(marker, "w", encoding="utf-8") as f:
        json.dump(PACKAGES[package], f)
        f.write("\n")


def build_surroundings(part, sh, sc, mod_folder, output, report, cactus):
    folder = os.path.join(mod_folder, PARTS[part])
    marker = os.path.join(folder, "complete.json")
    if os.path.isfile(marker):  # the plugin uses the folder again only when it is complete
        os.remove(marker)
    if part == "ground":
        surroundings.build_ground(sh, sc, mod_folder, report, lambda line: print(line, flush=True))
        old = os.path.join(output, OLD_GROUND)
        if os.path.isfile(os.path.join(old, "package.json")):
            shutil.rmtree(old)
            print(f"  removed the old package {OLD_GROUND} (replaced by {PARTS[part]})")
    else:
        surroundings.build_trees(sh, sc, mod_folder, report, lambda line: print(line, flush=True), cactus)
    with open(marker, "w", encoding="utf-8") as f:
        json.dump({"built": time.strftime("%Y-%m-%d %H:%M")}, f)
        f.write("\n")


def inside(path, folder):
    path, folder = os.path.normcase(os.path.realpath(path)), os.path.normcase(os.path.realpath(folder))
    return path == folder or path.startswith(folder + os.sep)


def main():
    parser = argparse.ArgumentParser(description="Build the graphics packages of xCara_LordGraphicsDE.")
    parser.add_argument("--crusader", help="folder of Stronghold Crusader: Definitive Edition")
    parser.add_argument("--stronghold", help="folder of Stronghold: Definitive Edition")
    parser.add_argument("--output", help="the mod's LordVariantPackages folder")
    parser.add_argument("--only", nargs="+", choices=list(PARTS), help="build only these parts")
    parser.add_argument("--bc7", choices=["ask", "yes", "no"], default="ask",
                        help="also write BC7 compressed atlas.dds files (a quarter of the video memory); needs texconv from "
                             "Microsoft DirectXTex, downloaded on first use")
    parser.add_argument("--texconv", help="use this texconv.exe instead of downloading it")
    parser.add_argument("--cactus", help="folder with replacement pictures 0.png .. 16.png for the Crusader cacti "
                                         "(default: Converter\\data\\cactus, if present)")
    parser.add_argument("--legacy-positions", action="store_true",
                        help="place some animation and unit images like early private builds did (up to 32 px off)")
    args = parser.parse_args()

    crusader = game_folder(CRUSADER_APP, args.crusader, "Stronghold Crusader: Definitive Edition", "--crusader")
    stronghold = game_folder(STRONGHOLD_APP, args.stronghold, "Stronghold: Definitive Edition", "--stronghold")
    parts = args.only or list(PARTS)
    output = args.output or find_output(crusader)
    if not output:
        sys.exit(f"Mod folder with {MOD_DLL} not found. Install the mod first or use --output \"<...>\\LordVariantPackages\".")
    output = os.path.abspath(output)
    for game in (crusader, stronghold):
        if game and data_folder(game) and inside(output, data_folder(game)):
            sys.exit("The output folder must not be inside a game data folder.")
    if stronghold and inside(output, stronghold):
        sys.exit("The output folder must not be inside the Stronghold folder.")
    os.makedirs(output, exist_ok=True)
    mod_folder = os.path.dirname(output)
    needed, free = sum(NEEDED_MB[p] for p in parts) + 100, shutil.disk_usage(output).free // 2**20
    if free < needed:
        sys.exit(f"Not enough disk space: about {needed} MB needed, {free} MB free.")

    print(f"Crusader:   {crusader}\nStronghold: {stronghold or '-'}\nOutput:     {output}")
    start = time.time()
    report = Report()
    sc = Game(data_folder(crusader))
    sh = Game(data_folder(stronghold), not args.legacy_positions)
    for part in parts:
        print(f"{PARTS[part]} ...", flush=True)
        if part in ("ground", "trees"):
            build_surroundings(part, sh, sc, mod_folder, output, report, args.cactus or CACTUS)
        else:
            build_stronghold(part, sh, sc, output, report)
        sc.release()
        sh.release()
    built = [os.path.join(mod_folder if p in ("ground", "trees") else output, PARTS[p]) for p in parts]
    texconv.compress(built, args.bc7, args.texconv, os.path.join(HERE, "tools"))
    print(f"Done in {time.time() - start:.0f} s.")
    if report.missing:
        print("\nWARNING - not everything was found (different game version?):")
        for line in report.missing:
            print("  " + line)
        sys.exit(2)
    print("Start the game again. The generated files are for your private use only; do not redistribute them.")


if __name__ == "__main__":
    main()

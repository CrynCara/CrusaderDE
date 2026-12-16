"""Stronghold look for the land of European AI lords: ground steps, fertile land, side faces, rocks, cliffs and trees.

Built from the user's own copies of Stronghold Crusader DE (the Crusader picture of every tile, for the blend) and
Stronghold DE (the Stronghold picture). Result, next to the LordVariantPackages folder:
  Ground/1..6/<group>/atlas.png + atlas.json   blend tiles desert -> grass (tile_land8, tile_land_macros, tile_chevrons)
  Ground/7/<group>/...                         full Stronghold land (also tile_land_and_stones, tile_land3, tile_rocks8,
                                               tile_cliffs)
  Ground/F1..F7, M1..M7/<group>/...            fertile land (strong green) and its edge (half green, half hay)
  Trees/<group>/atlas.png, atlas_m.png, atlas.json   Stronghold trees in Crusader numbering (foliage mask)
Rules:
  - Oasis grass (a Crusader tile that is mostly green) is not replaced in the ordinary grassland: farmland stays the
    strongest green. Fertile tiles get their own strong green atlases F1..F7 instead.
  - Ordinary Stronghold grass is toned to dry hay so that it differs from the fertile land.
  - Nearly identical pictures (water, marsh, pitch) are left out.
"""
import json
import os

import numpy as np
from PIL import Image

STEPS = range(1, 7)
SHARE = {1: .14, 2: .28, 3: .46, 4: .66, 5: .87}       # share of grass per transition step
STRAW = np.array([1.33, 1.05, .42])                     # transition: dry stalks
TONE, TONE_SHARE = np.array([1.28, 1.12, .5]), .9       # ordinary grassland: dry hay
BLEACH, BLEACH_TONE, LIGHTER = .55, np.array([1.22, 1.08, .62]), 1.12   # then bleached: farmland stays the strongest green
ATLAS_WIDTH = 4096
TREE_GROUPS = ('Tree_Oak', 'tree_pine', 'Tree_Chestnut', 'tree_apple', 'tree_shrub1', 'tree_shrub2')


class Source:
    """Sprites of one game, one group at a time: {number: (rgba uint8 array of the full rectangle, mask or None, pivot)}."""

    def __init__(self, game, masks=False):
        self.game, self.masks, self.name, self.group = game, masks, None, {}

    def get(self, group):
        if group != self.name:
            self.group, self.name = {}, None
            self.game.release()
            sprites = self.game.load(group, sorted(self.game.numbers(group)), masks=self.masks)
            self.group = {n: (np.asarray(s.image), None if s.mask is None else np.asarray(s.mask), s.pivot)
                          for n, s in sprites.items()}
            self.name = group
        return self.group


def rank(a):
    return a.ravel().argsort().argsort().reshape(a.shape) / a.size


def smooth(a, k):
    for _ in range(k):
        a = (a + np.roll(a, 1, 0) + np.roll(a, -1, 0) + np.roll(a, 1, 1) + np.roll(a, -1, 1)) / 5
    return a


def on_canvas(image, pivot, width, above, below):
    """Foot point (pivot, y from below) onto (width / 2, above)."""
    a = image.astype(float)
    h, w = a.shape[:2]
    px, py = round(pivot[0] * w), int(pivot[1] * h + .01)
    out = np.zeros((above + below, width, 4))
    x, y = width // 2 - px, above - (h - py)
    out[y:y + h, x:x + w] = a
    return out


def blend(a, b, t, noise):
    w = np.clip((t - noise) / .4 + .5, 0, 1) if t < 1 else np.ones_like(noise)
    ab = b[..., 3] / 255 * w
    aa = a[..., 3] / 255
    aa = np.where(b[..., 3] == 0, aa * (1 - w), aa)
    total = ab + aa * (1 - ab)
    out = np.zeros_like(a)
    s = np.maximum(total, 1e-6)[..., None]
    out[..., :3] = (b[..., :3] * ab[..., None] + a[..., :3] * (aa * (1 - ab))[..., None]) / s
    out[..., 3] = total * 255
    return out


def green_share(a):
    m = a[..., 3] > 0
    if not m.any():
        return 0
    r, g, b = a[..., 0][m], a[..., 1][m], a[..., 2][m]
    return ((g > r * 1.06) & (g > b * 1.15)).mean()


def tone_down(a):
    """Grass to dry hay; only greenish pixels change (stones and earth stay)."""
    out = a.copy()
    lum = a[..., :3].mean(-1, keepdims=True)
    gr = np.clip((a[..., 1] - np.maximum(a[..., 0] * .92, a[..., 2])) / 12 + .5, 0, 1)[..., None]
    out[..., :3] = a[..., :3] * (1 - TONE_SHARE * gr) + (lum * TONE).clip(0, 255) * TONE_SHARE * gr
    l2 = out[..., :3].mean(-1, keepdims=True)
    out[..., :3] = (out[..., :3] * (1 - BLEACH * gr) + (l2 * BLEACH_TONE * LIGHTER).clip(0, 255) * BLEACH * gr
                    + out[..., :3] * (LIGHTER - 1) * (1 - BLEACH) * gr)
    return out


def fill_edges(a, steps=4):
    """Continues the colour of the visible pixels into their transparent neighbours (alpha stays 0). Texture filtering also
    samples those at the edges of a tile; blend() leaves them black, which would show as thin dark lines between the tiles."""
    rgb, done = a[..., :3].astype('int32'), a[..., 3] > 0
    for _ in range(steps):
        total, count = np.zeros_like(rgb), np.zeros(done.shape, 'int32')
        for shift in ((0, 1), (0, -1), (1, 0), (-1, 0), (1, 1), (1, -1), (-1, 1), (-1, -1)):
            near = np.roll(done, shift, (0, 1))
            total += np.roll(rgb, shift, (0, 1)) * near[..., None]
            count += near
        new = ~done & (count > 0)
        rgb[new] = total[new] // count[new][:, None]
        done = done | new
    a[..., :3] = rgb
    return a


def pack(parts, folder, group, masks=None, separator=' '):
    """parts: [(nr, rgba uint8, pivot_x, pivot_y)]; the same image object is stored only once."""
    places, order = {}, []
    for _, t, _, _ in parts:
        if id(t) not in places:
            places[id(t)] = None
            order.append(t)
    order.sort(key=lambda t: -t.shape[0])
    x = y = row = 0
    for t in order:
        h, w = t.shape[:2]
        if x + w > ATLAS_WIDTH:
            x, y, row = 0, y + row + 2, 0
        places[id(t)] = (x, y)
        x += w + 2
        row = max(row, h)
    height = (y + row + 3) // 4 * 4
    atlas = np.zeros((height, ATLAS_WIDTH, 4), 'uint8')
    mask = np.zeros((height, ATLAS_WIDTH, 4), 'uint8') if masks else None
    for t in order:
        x, y = places[id(t)]
        h, w = t.shape[:2]
        atlas[y:y + h, x:x + w] = t
        if masks:
            mask[y:y + h, x:x + w] = masks[id(t)]
    frames = []
    for nr, t, px, py in parts:
        x, y = places[id(t)]
        h, w = t.shape[:2]
        name = f'{group}{separator}{nr:03d}' if separator == ' ' else f'{group}{separator}{nr}'
        frames.append({'name': name, 'rect': {'x': x, 'y': height - y - h, 'w': w, 'h': h},
                       'pivot': {'x': round(px, 6), 'y': round(py, 6)}})
    os.makedirs(folder, exist_ok=True)
    for stale in ('atlas.dds', 'atlas_m.dds', 'atlas_m.png'):
        if os.path.isfile(os.path.join(folder, stale)):
            os.remove(os.path.join(folder, stale))
    Image.fromarray(fill_edges(atlas)).save(os.path.join(folder, 'atlas.png'))
    if masks:
        Image.fromarray(mask).save(os.path.join(folder, 'atlas_m.png'))
    with open(os.path.join(folder, 'atlas.json'), 'w', encoding='utf-8') as f:
        json.dump({'pixelsPerUnit': 64, 'frames': frames}, f)
    return height


def crop(nr, a, width, above):
    ys, xs = np.nonzero(a[..., 3])
    y0, y1, x0, x1 = ys.min(), ys.max() + 1, xs.min(), xs.max() + 1
    t = np.ascontiguousarray(a[y0:y1, x0:x1])
    return nr, t, (width // 2 - x0) / t.shape[1], (y1 - above + .5) / t.shape[0]   # in game the foot lies on half pixels


def u8(a):
    return a.clip(0, 255).round().astype('uint8')


class Builder:
    def __init__(self, sh, sc, output, report):
        self.sh, self.sc = Source(sh), Source(sc)
        self.sh_masked = Source(sh, masks=True)
        self.output, self.report = output, report
        meadow = self.sh.get('tile_land8')
        self.meadow = np.concatenate([a[a[..., 3] > 0][:, :3] for n, (a, _, _) in sorted(meadow.items()) if n <= 128]).mean(0)

    # ---- ground with steps --------------------------------------------------------------------------------------------
    def fertile_pictures(self, n, d, f, hay, near, width, above, done_f, done_m):
        """F: fertile green. M: edge (thin grass next to fertile land) = patchy half green, half hay.
        Per step a transition from the Crusader picture d, without straw tint."""
        rng = np.random.default_rng(n + 7)
        lum = f[..., :3].mean(2)
        raw = rank(rank(smooth(rng.random(d.shape[:2]), 14)) * .75 + rank(smooth(rng.random(d.shape[:2]), 1)) * .25)
        noise = np.ones(d.shape[:2])
        gr = f[..., 3] > 0
        v = raw * .7 + (1 - lum / 255) * .3
        noise[gr] = v[gr].argsort().argsort() / gr.sum()
        only_d = near & ~gr
        noise[only_d] = .2 + .6 * raw[only_d]
        noise2 = rank(rank(smooth(np.random.default_rng(n + 11).random(d.shape[:2]), 6)) * .8
                      + rank(smooth(np.random.default_rng(n + 13).random(d.shape[:2]), 1)) * .2)
        edge = blend(hay, f, .5, noise2)
        for s in STEPS:
            for target, done in ((f, done_f), (edge, done_m)):
                b = blend(d, target, SHARE[s], noise) if s < 6 else target
                done[s].append(crop(n, u8(b), width, above))
        done_f[7].append(crop(n, u8(f), width, above))
        done_m[7].append(crop(n, u8(edge), width, above))

    def step_group(self, group, width, above, below):
        macros = group == 'tile_land_macros'
        sc_all = self.sc.get(group)
        sh = self.sh.get(group)
        match = None
        if group == 'tile_land8':      # Stronghold tints grass straw yellow with rising number (151..512); Crusader maps
            match = self.meadow        # put exactly these numbers on smoothed slopes
        if group == 'tile_chevrons':   # some Stronghold side faces are straw yellow: pull all to the meadow green
            match = self.meadow * .9
        if macros:                     # straw yellow tiles 613..918 lie as hard diamonds in the green: match their colour
            match = np.concatenate([sh[n][0][sh[n][0][..., 3] > 0][:, :3] for n in range(307, 460) if n in sh]).mean(0)
        done = {s: [] for s in range(1, 8)}
        same = oasis = 0
        fertile = group in ('tile_land8', 'tile_land_macros')
        done_f = {s: [] for s in range(1, 8)}
        done_m = {s: [] for s in range(1, 8)}
        for n in sorted(set(sh) & set(sc_all)):
            dim, dpiv = sc_all[n][0], sc_all[n][2]
            gim, gpiv = sh[n][0], sh[n][2]
            d = on_canvas(dim, dpiv, width, above, below)
            g = on_canvas(gim, gpiv, width, above, below)
            near = (d[..., 3] > 0) | (g[..., 3] > 0)
            if np.abs(d - g)[near][:, :3].mean() < 22:
                same += 1
                continue
            if fertile:
                f = g.copy()
                mf = f[f[..., 3] > 0][:, :3].mean(0)
                pull = .85 if mf[1] < mf[0] * 1.04 else .45           # straw/brown strongly, green ones lightly to meadow
                f[..., :3] *= (self.meadow * 1.04 * pull + mf * (1 - pull)) / mf
                f = f.clip(0, 255)
            m = g[g[..., 3] > 0][:, :3].mean(0)
            if macros and 613 <= n <= 918:
                g[..., :3] *= (match * .75 + m * .25) / m
            elif macros and m[0] >= m[1] * .98 and m[2] < m[0] * .55:   # straw yellow tuft tiles (1193..1344 and others)
                g[..., :3] *= (match * .7 + m * .3) / m
            elif group == 'tile_land8' and m[0] >= m[1] * .96:          # straw yellow grass -> meadow green, a little drier
                g[..., :3] *= (match * .8 + m * .2) / m * 1.1
            if group == 'tile_chevrons':
                m = g[g[..., 3] > 0][:, :3].mean(0)
                g[..., :3] *= (match * .8 + m * .2) / m
            g = tone_down(g.clip(0, 255))
            if fertile:
                self.fertile_pictures(n, d, f, g, near, width, above, done_f, done_m)
            if green_share(d) > .5:                                    # farmland stays Crusader in the ordinary grassland
                oasis += 1
                continue
            base = d
            if macros and (307 <= n <= 459 or 613 <= n <= 765):        # cracked ground with tufts lies in the same block
                k = n + (459 if n < 460 else 153)
                if k in sc_all:
                    base = on_canvas(sc_all[k][0], sc_all[k][2], width, above, below)
                    base = np.where(((base[..., 3] > 0) & (d[..., 3] > 0))[..., None], base, d)
            rng = np.random.default_rng(n)
            lum = g[..., :3].mean(2)
            raw = rank(rank(smooth(rng.random(d.shape[:2]), 14)) * .75 + rank(smooth(rng.random(d.shape[:2]), 1)) * .25)
            noise = np.ones(d.shape[:2])
            gr = g[..., 3] > 0
            v = raw * .7 + (1 - lum / 255) * .3
            noise[gr] = v[gr].argsort().argsort() / gr.sum()
            only_d = near & ~gr
            noise[only_d] = .2 + .6 * raw[only_d]
            straw = g.copy()
            straw[..., :3] = g[..., :3] * .5 + (lum[..., None] * STRAW).clip(0, 255) * .5
            for s in STEPS:
                b = blend(blend(d, base, 1, noise), straw, SHARE[s], noise) if s < 6 else blend(straw, g, .5, noise)
                if s == 1:
                    b = blend(blend(d, base, .5, noise), straw, SHARE[1], noise)
                done[s].append(crop(n, u8(b), width, above))
            done[7].append(crop(n, u8(g), width, above))
        for s in range(1, 8):
            pack(done[s], os.path.join(self.output, 'Ground', str(s), group), group)
            if fertile:
                pack(done_f[s], os.path.join(self.output, 'Ground', f'F{s}', group), group)
                pack(done_m[s], os.path.join(self.output, 'Ground', f'M{s}', group), group)
        return f'{len(done[7])} images per step ({same} same as Crusader, {oasis} oasis grass kept)'

    # ---- hard groups: full step only ----------------------------------------------------------------------------------
    @staticmethod
    def grey(a):
        """A Crusader rock without a Stronghold counterpart: yellow -> grey green."""
        o = a.astype(float)
        lum = o[..., :3].mean(-1, keepdims=True)
        o[..., :3] = (o[..., :3] * .2 + lum * np.array([.86, .9, .8]) * .8) * .88
        return o.clip(0, 255).astype('uint8')

    def hard_group(self, group, grass=False, recolour=False):
        sc_all = self.sc.get(group)
        sh = self.sh.get(group)
        parts, replaced = [], 0
        for n in sorted(set(sh) | (set(sc_all) if recolour else set())):
            if n in sh:
                a, piv = sh[n][0].astype(float), sh[n][2]
                f = a[a[..., 3] > 0][:, :3].mean(0)
                if f[2] > f[0] * 2 and f[2] > f[1] * 2:                # blue placeholder: the Crusader picture in grey
                    if n not in sc_all:
                        continue
                    parts.append((n, self.grey(sc_all[n][0]), *sc_all[n][2]))
                    replaced += 1
                    continue
                if grass and n in sc_all and green_share(sc_all[n][0].astype(float)) > .5:
                    continue
                if grass:
                    a = tone_down(a)
                a = u8(a)
            else:
                a, piv = self.grey(sc_all[n][0]), sc_all[n][2]
                replaced += 1
            parts.append((n, a, *piv))
        pack(parts, os.path.join(self.output, 'Ground', '7', group), group)
        return f'{len(parts)} images ({replaced} Crusader pictures in grey)'

    # ---- trees --------------------------------------------------------------------------------------------------------
    @staticmethod
    def birch(n):
        """Crusader: 4 sizes x 25 sway frames, then 4 x 12 felling frames. Stronghold: 2 x 25, then 23 felling frames."""
        if n < 100:
            return min(n // 25 // 2, 1) * 25 + n % 25
        k = n - 100
        return min(50 + (k // 12 // 2) * 12 + k % 12, 72)

    def tree_group(self, group, mapping=None):
        crusader = sorted(self.sc.game.numbers(group))
        sh = self.sh_masked.get(group)
        parts, masks, loaded = [], {}, {}
        for n in crusader:
            q = mapping(n) if mapping else n
            if q not in sh:
                continue
            if q not in loaded:
                a = np.ascontiguousarray(sh[q][0])
                m = sh[q][1] if sh[q][1] is not None else np.zeros_like(a)
                if m.shape != a.shape:
                    m = np.zeros_like(a)
                loaded[q] = a
                masks[id(a)] = m
            parts.append((n, loaded[q], *sh[q][2]))
        if len(parts) < len(crusader):
            self.report.missing.append(f'Stronghold {group}: {len(crusader) - len(parts)} tree images not found')
        pack(parts, os.path.join(self.output, 'Trees', group), group, masks, separator='-')
        return f'{len(parts)} images'

    def cactus_group(self, folder):
        """Own replacement pictures for the Crusader cacti (Stronghold has none): <folder>/<nr>.png in template size."""
        sc_all = self.sc.get('tree_cactii')
        parts = []
        for n in sorted(sc_all):
            p = os.path.join(folder, f'{n}.png')
            if not os.path.isfile(p):
                continue
            a = np.asarray(Image.open(p).convert('RGBA'))
            h, w = sc_all[n][0].shape[:2]
            px, py = sc_all[n][2][0] * w, sc_all[n][2][1] * h       # foot point in pixels of the template (y from below)
            ys, xs = np.nonzero(a[..., 3] > 8)
            y0, y1, x0, x1 = ys.min(), ys.max() + 1, xs.min(), xs.max() + 1
            t = np.ascontiguousarray(a[y0:y1, x0:x1])
            parts.append((n, t, (px - x0) / t.shape[1], (py - (a.shape[0] - y1)) / t.shape[0]))
        if not parts:
            return None
        pack(parts, os.path.join(self.output, 'Trees', 'tree_cactii'), 'tree_cactii', separator='-')
        return f'{len(parts)} images'

    def release(self):
        for s in (self.sh, self.sc, self.sh_masked):
            s.group, s.name = {}, None
            s.game.release()


GROUND_STEPS = [('tile_land8', 96, 96, 48), ('tile_land_macros', 96, 96, 48), ('tile_chevrons', 96, 8, 96)]
GROUND_HARD = [('tile_land_and_stones', {'grass': True}), ('tile_land3', {}), ('tile_rocks8', {'recolour': True}),
               ('tile_cliffs', {})]


def build_ground(sh, sc, output, report, log):
    b = Builder(sh, sc, output, report)
    total = len(GROUND_STEPS) + len(GROUND_HARD)
    for i, (group, *size) in enumerate(GROUND_STEPS, 1):
        log(f'  {i:2d}/{total} {group}: {b.step_group(group, *size)}')
    for i, (group, options) in enumerate(GROUND_HARD, len(GROUND_STEPS) + 1):
        log(f'  {i:2d}/{total} {group}: {b.hard_group(group, **options)}')
    b.release()


def build_trees(sh, sc, output, report, log, cactus_folder=None):
    b = Builder(sh, sc, output, report)
    groups = list(TREE_GROUPS) + ['tree_birch']
    for i, group in enumerate(groups, 1):
        log(f'  {i:2d}/{len(groups) + 1} {group}: {b.tree_group(group, b.birch if group == "tree_birch" else None)}')
    done = b.cactus_group(cactus_folder) if cactus_folder and os.path.isdir(cactus_folder) else None
    log(f'  {len(groups) + 1:2d}/{len(groups) + 1} tree_cactii: ' + (done or 'no replacement pictures, cacti stay'))
    b.release()

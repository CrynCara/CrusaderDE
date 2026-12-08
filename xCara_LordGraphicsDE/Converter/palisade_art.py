"""Drawing code for the wooden palisade (own artwork, no game pixels in this file).

All shapes are in the game's 2:1 view: a circle (cut face of a log) appears as an ellipse of half the height.
Random numbers come from numpy generators with fixed seeds, so every run draws the same logs.
"""
import numpy as np
from PIL import Image

EXTRA = 14          # rows added above a wall strip for the log ends
EXTRA_TOP = 18      # further rows for the logs that fill the top of a wall
WOOD_LIGHT = np.array([214, 168, 112], float)
WOOD_DARK = np.array([160, 112, 66], float)
BARK = np.array([58, 40, 24], float)


def top_edge(x):
    """First opaque row of column x in a 64 px wide wall strip (V shaped upper edge)."""
    return x // 2 if x < 32 else (63 - x) // 2


def _grooves(a, start, end):
    """Borders between the logs of one wall side: minima of the column brightness."""
    light = np.array([a[top_edge(x) + 4:top_edge(x) + 200, x, :3].mean() for x in range(64)])
    g = [start]
    for x in range(start + 4, end - 3):
        if light[x] <= light[x - 1] and light[x] <= light[x + 1] and light[x] < np.median(light[start:end]) * 0.9 \
                and x - g[-1] >= 7:
            g.append(x)
    if end - g[-1] < 7:
        g[-1] = end
    else:
        g.append(end)
    return g


def _cut_face(o, cx, cy, ax, ay, tone, turn):
    """One oval cut face (half axes ax, ay around cx, cy) with growth rings and a bark rim."""
    for y in range(int(np.floor(cy - ay)), int(np.ceil(cy + ay)) + 1):
        for x in range(max(0, int(np.floor(cx - ax)), -1), min(o.shape[1], int(np.ceil(cx + ax)) + 1, 100)):
            dx = (x - cx) / ax
            dy = (y + 0.5 - cy) / ay
            d = dx * dx + dy * dy
            if d > 1 or y < 0:
                continue
            rr = np.sqrt(d)
            if rr > 0.82:
                colour = BARK * (1.1 if dy < 0 else 0.9)
            else:
                ring = 0.5 + 0.5 * np.cos(rr * 9.5 + 0.6 * np.sin(np.arctan2(dy, dx) * 3 + turn))
                colour = (WOOD_DARK + (WOOD_LIGHT - WOOD_DARK) * (0.35 + 0.65 * ring)) * tone * (1.0 - 0.10 * (dy + 1) / 2)
            o[y, x, :3] = np.clip(colour, 0, 255)
            o[y, x, 3] = 255


def wall_strip(image, rng, hand_set):
    """Palisade wall strip (64 px wide) with round log ends on top. hand_set: [(cx, cy, ax, ay)] of hand placed ends in
    coordinates of the finished image; they take priority, detected logs stay only where they do not overlap them."""
    a = np.asarray(image.convert("RGBA")).astype(float)
    h = a.shape[0]
    o = np.zeros((h + EXTRA, 64, 4))
    o[EXTRA:] = a
    found = []
    for start, end in ((0, 32), (32, 64)):
        g = _grooves(a, start, end)
        for left, right in zip(g[:-1], g[1:]):
            cx = (left + right) / 2 - 0.5
            ax = (right - left) / 2
            found.append((cx, top_edge(int(round(cx))) + EXTRA - ax / 2, ax, start))
    logs = []
    if hand_set:
        for cx, cy, ax, ay in hand_set:
            ax = max(2.0, ax - 0.4)
            logs.append((cx, cy - EXTRA_TOP, ax, 0 if cx < 32 else 32))
        for cx, cy, ax, side in found:
            if all(np.hypot(cx - vx, 2 * (cy - vy)) >= ax + vr - 0.5 for vx, vy, vr, _ in logs[:len(hand_set)]):
                logs.append((cx, cy, ax, side))
    else:
        logs = found
    drawn = []
    for cx, cy, ax, side in sorted(logs, key=lambda t: t[1]):  # back to front
        ay = ax / 2
        tone = rng.uniform(0.88, 1.08)
        turn = rng.uniform(0, 6.28)
        drawn.append((cx, cy, ax, ay, tone, turn, side))
        for x in range(max(0, int(np.floor(cx - ax))), min(64, int(np.ceil(cx + ax)) + 1)):
            dx = (x - cx) / ax
            if abs(dx) > 1:
                continue
            half = ay * np.sqrt(max(0.0, 1 - dx * dx))
            lower_arc = cy + half
            old = top_edge(x) + EXTRA
            for y in range(int(np.floor(cy)), old):  # side of the log up to the old edge, bark copied from below
                if y >= lower_arc - 0.5:
                    q = min(h + EXTRA - 1, old + (old - y) % 6)
                    o[y, x] = o[q, x]
                    o[y, x, 3] = 255
        _cut_face(o, cx, cy, ax, ay, tone, turn)
    o = _fill_top(o, drawn, rng)
    return Image.fromarray(o.astype(np.uint8), "RGBA")


def _fill_top(o, front, rng, gap=0.6, rmin=3.0, overhang=0.4):
    """Fills the top of the wall tile with further logs. Computed in (x, 2y), where every cut face is a circle. Each new
    log touches two existing ones (or one and the tile edge); the front-most free place is used first."""
    above = EXTRA_TOP
    n = np.zeros((o.shape[0] + above, 64, 4))
    n[above:] = o
    foreground = n.copy()
    my = above + EXTRA + 15 - 16
    for y in range(n.shape[0]):
        for x in range(64):
            if abs(x + 0.5 - 32) / 32 + abs(y + 0.5 - my) / 16 <= 1.0 and n[y, x, 3] == 0:
                n[y, x, :3] = np.array([62, 44, 28]) * rng.uniform(0.8, 1.15)
                n[y, x, 3] = 255
    m = 2 * my
    circles = [(cx, 2 * (cy + above), ax) for cx, cy, ax, ay, tone, turn, side in front]
    q = 1 / np.sqrt(2)
    # (point, outward normal, rear edge?); rear edges may be overlapped by overhang * radius
    edges = [((0, m), (-q, -q), True), ((64, m), (q, -q), True), ((64, m), (q, q), False), ((0, m), (-q, q), False)]
    corners = {True: [((0, m), (32, m - 32)), ((32, m - 32), (64, m))],
               False: [((64, m), (32, m + 32)), ((32, m + 32), (0, m))]}
    typical = np.median([p[2] for p in front])
    border = []
    for rear in (True, False):
        for ((x0, y0), (x1, y1)), (_, nv, _) in zip(corners[rear], [k for k in edges if k[2] == rear]):
            away = overhang * typical if rear else 0.0
            for t in np.linspace(0, 1, 50):
                border.append((x0 + (x1 - x0) * t + nv[0] * away, y0 + (y1 - y0) * t + nv[1] * away, 0.0))

    def inside(x, y2, r):
        for p0, nv, rear in edges:
            d = -((x - p0[0]) * nv[0] + (y2 - p0[1]) * nv[1])
            if d < (-overhang * r if rear else r):
                return False
        return True

    def free(x, y2, r):
        for kx, ky, kr in circles:
            if (x - kx) ** 2 + (y2 - ky) ** 2 < (kr + r + gap - 1e-6) ** 2:
                return False
        return inside(x, y2, r)

    def places(r):
        objects = circles + border
        result = []
        for i in range(len(circles)):
            ax_, ay_, ar = circles[i]
            for j in range(len(objects)):
                if j == i or (j < len(circles) and j < i):
                    continue
                bx, by, br = objects[j]
                d = np.hypot(bx - ax_, by - ay_)
                ra, rb = ar + r + gap, br + r + (gap if br > 0 else 0)
                if d == 0 or d > ra + rb or d < abs(ra - rb):
                    continue
                aa = (ra * ra - rb * rb + d * d) / (2 * d)
                hh = np.sqrt(max(0.0, ra * ra - aa * aa))
                px, py = ax_ + aa * (bx - ax_) / d, ay_ + aa * (by - ay_) / d
                for sign in (1, -1):
                    result.append((px + sign * hh * (by - ay_) / d, py - sign * hh * (bx - ax_) / d))
        return result

    size = np.median([p[2] for p in front])
    new = []
    for _ in range(80):
        wanted = size * rng.uniform(0.88, 1.12)
        placed = False
        r = wanted
        while r >= rmin and not placed:
            candidates = [(x, y2) for x, y2 in places(r) if free(x, y2, r)]
            if candidates:
                x, y2 = max(candidates, key=lambda t: (t[1], -abs(t[0] - 32)))
                circles.append((x, y2, r))
                new.append((x, y2 / 2, r, rng.uniform(0.88, 1.06), rng.uniform(0, 6.28)))
                placed = True
            else:
                r *= 0.85
        if not placed:
            break
    for x, y, r, tone, turn in sorted(new, key=lambda t: t[1]):
        _cut_face(n, x, y, r, r / 2, tone, turn)
    # side of each new log: continue with bark downwards until it meets the picture
    body = above + EXTRA + 40
    for x0, y0, r, tone, turn in new:
        for x in range(max(0, int(np.floor(x0 - r))), min(64, int(np.ceil(x0 + r)) + 1)):
            dx = (x - x0) / r
            if abs(dx) > 1:
                continue
            y = int(np.floor(y0 + (r / 2) * np.sqrt(1 - dx * dx)))
            for k in range(18):
                yy = y + k
                if yy >= n.shape[0] or n[yy, x, 3] > 0:
                    break
                row = body + (yy * 7 + x * 3) % 60
                n[yy, x, :3] = n[row, x, :3] * (0.75 + 0.25 * abs(dx)) * tone
                n[yy, x, 3] = 255
    sel = foreground[..., 3] > 0
    n[sel] = foreground[sel]
    for x in range(64):  # no holes below the highest pixel of a column
        column = np.nonzero(n[:, x, 3] > 0)[0]
        if len(column) == 0:
            continue
        for y in range(column[0], n.shape[0]):
            if n[y, x, 3] == 0:
                row = body + (y * 7 + x * 3) % 60
                n[y, x, :3] = n[row, x, :3] * 0.8
                n[y, x, 3] = 255
    return n


def fill_piece(image, rng):
    """Corner column between two wall strips: log ends about 16 px wide on top; EXTRA rows higher (pivot is at the bottom)."""
    a = np.asarray(image.convert("RGBA")).astype(float)
    h, w = a.shape[:2]
    top = [int(np.argmax(a[:, x, 3] > 0)) if (a[:, x, 3] > 0).any() else h for x in range(w)]
    o = np.zeros((h + EXTRA, w, 4))
    o[EXTRA:] = a
    used = [x for x in range(w) if top[x] < h]
    x0, x1 = (used[0], used[-1] + 1) if used else (0, w)
    k = max(1, round((x1 - x0) / 16))
    g = [x0] + [int(round(x0 + i * (x1 - x0) / k + rng.uniform(-1.5, 1.5))) for i in range(1, k)] + [x1]
    for left, right in zip(g[:-1], g[1:]):
        cx = (left + right) / 2 - 0.5
        ax = (right - left) / 2
        ay = ax / 2
        edge = min(top[max(left, 0):right]) + EXTRA
        cy = edge - ay
        for x in range(left, right):
            dx = (x - cx) / ax
            if abs(dx) > 1:
                continue
            old = top[x] + EXTRA
            for y in range(int(np.floor(cy)), old):
                q = min(h + EXTRA - 1, old + (old - y) % 6)
                o[y, x] = o[q, x]
                o[y, x, 3] = 255
        _cut_face(o, cx, cy, ax, ay, rng.uniform(0.88, 1.08), rng.uniform(0, 6.28))
    return Image.fromarray(o.astype(np.uint8), "RGBA")


# --- walkway of low walls: a tile of log ends, used to texture the small cobble pieces ----------------------------------
def walkway_tile(variant=0):
    """64 x 36 diamond of log ends (4 rows of 4 logs, periodic)."""
    w_px, h_px, cy_row, over = 64, 36, 18, 4
    w, h = w_px * over, (h_px + 8) * over
    oy = 8 * over
    rng = np.random.default_rng(500 + variant)
    earth = np.array([62, 44, 28], float)
    img = np.zeros((h, w, 3))
    img[:] = earth
    img *= (0.8 + 0.4 * rng.random((h, w)))[..., None] ** 0.5
    yy, xx = np.mgrid[0:h, 0:w].astype(float)
    items = []
    for s in _walkway_logs(variant):
        for du in (-1, 0, 1):
            for dv in (-1, 0, 1):
                u, v = s["u"] + du, s["v"] + dv
                if abs(u) - s["r"] > 0.55 or abs(v) - s["r"] > 0.55:
                    continue
                items.append((u + v, u, v, s))
    for _, u, v, s in sorted(items, key=lambda t: t[0]):
        cx = (32 + (u - v) * 32) * over
        cy = (cy_row + (u + v) * 16) * over + oy - s["up"] * over
        ax, ay = s["r"] * 32 * np.sqrt(2) * over, s["r"] * 16 * np.sqrt(2) * over
        if s["up"] > 0:
            m = (np.abs(xx - cx) <= ax) & (yy >= cy) & \
                (yy <= cy + ay * np.sqrt(np.clip(1 - ((xx - cx) / ax) ** 2, 0, 1)) + s["up"] * over)
            img[m] = BARK * 0.9
        dx = (xx - cx) / ax
        dy = (yy - cy) / ay
        d = dx * dx + dy * dy
        sel = d <= 1
        rr = np.sqrt(d[sel])
        wi = np.arctan2(dy[sel], dx[sel])
        ring = 0.5 + 0.5 * np.cos(rr * s["rings"] + 0.6 * np.sin(wi * 3 + s["turn"]))
        colour = (WOOD_DARK + (WOOD_LIGHT - WOOD_DARK) * (0.35 + 0.65 * ring)[:, None]) * s["tone"]
        colour *= (1.0 - 0.10 * (dy[sel] + 1) / 2)[:, None]
        rim = rr > 0.84
        colour[rim] = BARK * np.where(dy[sel][rim] < 0, 1.1, 0.9)[:, None]
        img[sel] = colour
    small = Image.fromarray(np.clip(img, 0, 255).astype(np.uint8), "RGB").resize((w_px, h_px + 8),
                                                                              Image.Resampling.LANCZOS)
    a = np.zeros((h_px + 8, w_px, 4), np.uint8)
    a[..., :3] = np.asarray(small)
    y2, x2 = np.mgrid[0:h_px + 8, 0:w_px]
    diamond = np.abs(x2 + 0.5 - 32) / 32 + np.abs(y2 - 8 + 0.5 - cy_row) / 16 <= 1.03
    a[..., 3] = np.where(diamond, 255, 0)
    return a[8:]


def _walkway_logs(variant):
    result = []
    for j in range(4):
        for i in range(4):
            u = -0.5 + 0.125 + i * 0.25 + (0.125 if j % 2 else 0.0)
            v = -0.5 + 0.125 + j * 0.25
            u = (u + 0.5) % 1 - 0.5
            edge = (abs(abs(u) - 0.5) < 0.13) or (abs(abs(v) - 0.5) < 0.13)
            seed = int((u + 0.5) * 800) * 1000 + int((v + 0.5) * 800) + (0 if edge else 100000 * (variant + 1))
            rng = np.random.default_rng(seed)
            if not edge:
                u += rng.uniform(-0.012, 0.012)
                v += rng.uniform(-0.012, 0.012)
            result.append(dict(u=u, v=v, r=0.112 if edge else rng.uniform(0.104, 0.118), tone=rng.uniform(0.86, 1.08),
                               turn=rng.uniform(0, 6.28), up=0.0 if edge else rng.uniform(0, 1.5),
                               rings=rng.uniform(8.5, 11)))
    return result


def textured_like(mask_image, tile):
    """Lays the walkway tile periodically, cut to the shape of mask_image; dark seams between tiles are smoothed."""
    shape = np.asarray(mask_image)
    h, w = shape.shape[:2]
    big = np.zeros((h + 72, w + 128, 4), np.uint8)
    for ty in range(-1, (h + 72) // 36 + 1):
        for tx in range(-1, (w + 128) // 64 + 1):
            for ox, oy in ((0, 0), (32, 18)):
                x0, y0 = tx * 64 + ox, ty * 36 + oy
                area = big[max(0, y0):y0 + 36, max(0, x0):x0 + 64]
                src = tile[max(0, -y0):max(0, -y0) + area.shape[0], max(0, -x0):max(0, -x0) + area.shape[1]]
                sel = src[..., 3] > 0
                area[sel] = src[sel]
    b = big[:h, :w].astype(float)
    b[..., 3] = np.where(shape[..., 3] > 0, 255, 0)
    for _ in range(3):
        light = b[..., :3] @ [.299, .587, .114]
        for y, x in zip(*np.nonzero((light < 45) & (b[..., 3] > 0))):
            near = [b[yy, xx, :3] for yy in range(max(0, y - 1), min(h, y + 2)) for xx in range(max(0, x - 1), min(w, x + 2))
                    if b[yy, xx, 3] > 0 and (b[yy, xx, :3] @ [.299, .587, .114]) >= 45]
            if near:
                b[y, x, :3] = np.mean(near, axis=0)
    b[b[..., 3] == 0] = 0
    return Image.fromarray(b.astype(np.uint8), "RGBA")

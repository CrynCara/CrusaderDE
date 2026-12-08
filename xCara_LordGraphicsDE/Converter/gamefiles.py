"""Reads sprites from a local installation of a Stronghold Definitive Edition game (Unity). Read only.

Sprite names are "<group> <nnn>" or "<group>-<n>". A sprite is returned padded to its full rectangle (m_Rect), so that the
pivot is valid. Team colour masks come from the texture "<atlas>_m", cut with the same mesh as the sprite itself.
"""
import os
import re

import UnityPy
from PIL import Image
from UnityPy.export import SpriteHelper

NAME = re.compile(r"^(?P<g>[A-Za-z0-9_]+?)[ -](?P<n>\d+)$")


class Sprite:
    __slots__ = ("image", "mask", "pivot")

    def __init__(self, image, mask, pivot):
        self.image, self.mask, self.pivot = image, mask, pivot


class Game:
    def __init__(self, data_folder, exact_positions=True):
        # Some sprites come out of UnityPy already padded to the full rectangle although they have a texture offset.
        # exact_positions=False shifts them by that offset once more (early private packages did that).
        self.exact_positions = exact_positions
        path = os.path.join(data_folder, "resources.assets")
        if not os.path.isfile(path):
            raise FileNotFoundError(path)
        self.env = UnityPy.load(path)
        self.sprites, self.textures = {}, {}
        for obj in self.env.objects:
            kind = obj.type.name
            if kind == "Sprite":
                m = NAME.match(obj.peek_name() or "")
                if m:
                    self.sprites.setdefault(m["g"], {})[int(m["n"])] = obj
            elif kind == "Texture2D":
                self.textures[obj.peek_name()] = obj

    def numbers(self, group):
        return set(self.sprites.get(group, ()))

    def load(self, group, numbers, masks=True):
        """{number: Sprite} for all requested numbers that exist."""
        have = self.sprites.get(group, {})
        todo = []
        for nr in numbers:
            if nr in have:
                data = have[nr].read()
                todo.append((data.m_RD.texture.path_id, nr, data))
        todo.sort(key=lambda t: (t[0], t[1]))
        result, mask_name, mask_texture = {}, None, None
        for _, nr, data in todo:
            part = data.image.convert("RGBA")
            w, h = int(round(data.m_Rect.width)), int(round(data.m_Rect.height))
            off = data.m_RD.textureRectOffset
            at = (int(round(off.x)), h - int(round(off.y)) - part.height)
            if self.exact_positions and part.size == (w, h):
                at = (0, 0)
            image = Image.new("RGBA", (w, h), (0, 0, 0, 0))
            image.paste(part, at)
            mask = None
            if masks:
                name = data.m_RD.texture.read().m_Name + "_m"
                if name in self.textures:
                    if name != mask_name:  # one mask texture at a time (they are large)
                        mask_texture = None
                        mask_texture = self.textures[name].read().image.convert("RGBA").transpose(
                            Image.Transpose.FLIP_TOP_BOTTOM)
                        mask_name = name
                    cut = _cut_like_sprite(data, mask_texture)
                    if cut is not None and cut.size == part.size:
                        # opaque wherever the sprite is visible (the team colour shader darkens half-transparent masks)
                        cut.putalpha(part.getchannel("A").point(lambda v: 255 if v > 0 else 0))
                        mask = Image.new("RGBA", (w, h), (0, 0, 0, 0))
                        mask.paste(cut, at)
            result[nr] = Sprite(image, mask, (round(data.m_Pivot.x, 6), round(data.m_Pivot.y, 6)))
        return result

    def load_rectangular(self, group, numbers):
        """Like load(), always exactly placed, the mask cut as a plain rectangle on the neutral mask colour. Used for the
        horse archer, whose rider and horse layers are combined."""
        have = self.sprites.get(group, {})
        result, mask_name, mask_texture = {}, None, None
        for nr in sorted(numbers):
            if nr not in have:
                continue
            data = have[nr].read()
            part = data.image.convert("RGBA")
            w, h = int(round(data.m_Rect.width)), int(round(data.m_Rect.height))
            off, rect = data.m_RD.textureRectOffset, data.m_RD.textureRect
            at = (int(round(off.x)), h - int(round(off.y)) - part.height)
            image = Image.new("RGBA", (w, h), (0, 0, 0, 0))
            image.paste(part, (0, 0) if part.size == (w, h) else at)
            mask = None
            name = data.m_RD.texture.read().m_Name + "_m"
            if name in self.textures:
                if name != mask_name:
                    mask_texture = None
                    mask_texture = self.textures[name].read().image.convert("RGBA").transpose(Image.Transpose.FLIP_TOP_BOTTOM)
                    mask_name = name
                cut = mask_texture.crop((rect.x, rect.y, rect.x + rect.width, rect.y + rect.height)).transpose(
                    Image.Transpose.FLIP_TOP_BOTTOM)
                mask = Image.new("RGBA", (w, h), (127, 127, 255, 255))
                mask.paste(cut, (int(round(off.x)), h - int(round(off.y)) - cut.height))
            result[nr] = Sprite(image, mask, (round(data.m_Pivot.x, 6), round(data.m_Pivot.y, 6)))
        return result

    def release(self):
        """Drops the decoded atlas textures UnityPy keeps in memory."""
        for obj in self.env.objects:
            cache = getattr(obj.assets_file, "_cache", None)
            if cache is not None:
                cache.clear()
            break


def _cut_like_sprite(sprite, texture_bottom_up):
    """Same cut as UnityPy.export.SpriteHelper.get_image_from_sprite, taken from another texture."""
    rd = sprite.m_RD
    rect = rd.textureRect
    image = texture_bottom_up.crop((rect.x, rect.y, rect.x + rect.width, rect.y + rect.height))
    settings = SpriteHelper.SpriteSettings(rd.settingsRaw)
    if settings.packingMode == SpriteHelper.SpritePackingMode.kSPMTight:
        mesh = SpriteHelper.MeshHandler(rd, sprite.object_reader.version)
        mesh.process()
        if mesh.m_UV0 and any(u or v for u, v in mesh.m_UV0):
            image = SpriteHelper.render_sprite_mesh(sprite, mesh, texture_bottom_up)
        else:
            image = SpriteHelper.mask_sprite(sprite, mesh, image)
    return image.transpose(Image.Transpose.FLIP_TOP_BOTTOM)

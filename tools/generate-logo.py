"""Generate the First Draft light/dark logo masters from vector geometry.

The dark master also feeds the Windows multi-resolution icon and in-app mark.
Requires Pillow. No source artwork or background-removal step is involved.
"""
from pathlib import Path
from xml.sax.saxutils import quoteattr

from PIL import Image, ImageColor, ImageDraw


ROOT = Path(__file__).resolve().parent.parent
ASSETS = ROOT / "src" / "windows" / "assets"
SIZE = 1024
SUPERSAMPLE = 4

PALETTES = {
    "dark": {
        "tile": "#101318",
        "border": "#2A3038",
        "paper": "#6AC5FF",
        "margin": "#FF465C",
        "wave": "#F7FAFF",
    },
    "light": {
        "tile": "#FCFCFA",
        "border": "#D5DCE6",
        "paper": "#68AEDD",
        "margin": "#F0324E",
        "wave": "#15181D",
    },
}

RULE_Y = (286, 403, 520, 637, 754)
WAVE = (
    (300, 0, "dot"),
    (340, 0, "dot"),
    (380, 76, "bar"),
    (420, 158, "bar"),
    (460, 236, "bar"),
    (500, 146, "bar"),
    (540, 72, "bar"),
    (580, 112, "bar"),
    (620, 58, "bar"),
    (660, 246, "bar"),
    (700, 374, "bar"),
    (740, 488, "bar"),
    (780, 374, "bar"),
    (820, 246, "bar"),
    (860, 116, "bar"),
    (900, 0, "dot"),
    (934, 0, "dot"),
)


def scaled(value: int) -> int:
    return value * SUPERSAMPLE


def svg(palette: dict[str, str]) -> str:
    rules = "".join(
        f'<line x1="132" y1="{y}" x2="916" y2="{y}"/>' for y in RULE_Y
    )
    waveform = []
    for x, height, kind in WAVE:
        if kind == "dot":
            waveform.append(f'<circle cx="{x}" cy="520" r="12"/>')
        else:
            width = 30 if height >= 350 else 26
            waveform.append(
                f'<line x1="{x}" y1="{520 - height // 2}" x2="{x}" '
                f'y2="{520 + height // 2}" stroke-width="{width}"/>'
            )
    return f'''<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 1024 1024">
  <rect x="48" y="48" width="928" height="928" rx="212" fill={quoteattr(palette["tile"])} stroke={quoteattr(palette["border"])} stroke-width="10"/>
  <g stroke={quoteattr(palette["paper"])} stroke-width="14">{rules}</g>
  <line x1="260" y1="158" x2="260" y2="866" stroke={quoteattr(palette["margin"])} stroke-width="18"/>
  <g fill={quoteattr(palette["wave"])} stroke={quoteattr(palette["wave"])} stroke-linecap="round">{''.join(waveform)}</g>
</svg>
'''


def raster(palette: dict[str, str]) -> Image.Image:
    canvas = Image.new("RGBA", (scaled(SIZE), scaled(SIZE)), (0, 0, 0, 0))
    draw = ImageDraw.Draw(canvas)
    draw.rounded_rectangle(
        (scaled(48), scaled(48), scaled(976), scaled(976)),
        radius=scaled(212),
        fill=palette["tile"],
        outline=palette["border"],
        width=scaled(10),
    )
    for y in RULE_Y:
        draw.line(
            (scaled(132), scaled(y), scaled(916), scaled(y)),
            fill=palette["paper"],
            width=scaled(14),
        )
    draw.line(
        (scaled(260), scaled(158), scaled(260), scaled(866)),
        fill=palette["margin"],
        width=scaled(18),
    )
    for x, height, kind in WAVE:
        if kind == "dot":
            radius = scaled(12)
            draw.ellipse(
                (scaled(x) - radius, scaled(520) - radius, scaled(x) + radius, scaled(520) + radius),
                fill=palette["wave"],
            )
            continue
        width = scaled(30 if height >= 350 else 26)
        draw.rounded_rectangle(
            (
                scaled(x) - width // 2,
                scaled(520 - height // 2),
                scaled(x) + width // 2,
                scaled(520 + height // 2),
            ),
            radius=width // 2,
            fill=palette["wave"],
        )
    return canvas.resize((SIZE, SIZE), Image.Resampling.LANCZOS)


def main() -> None:
    ASSETS.mkdir(parents=True, exist_ok=True)
    images = {}
    for name, palette in PALETTES.items():
        (ASSETS / f"FirstDraft-{name}.svg").write_text(svg(palette), encoding="utf-8")
        images[name] = raster(palette)
        images[name].save(ASSETS / f"FirstDraft-{name}.png", optimize=True)
    assert images["dark"].getchannel("A").tobytes() == images["light"].getchannel("A").tobytes()
    assert images["dark"].getpixel((0, 0))[3] == 0
    for name, palette in PALETTES.items():
        assert images[name].getpixel((512, 200))[:3] == ImageColor.getrgb(palette["tile"])
        assert images[name].getpixel((150, 286))[:3] == ImageColor.getrgb(palette["paper"])
        assert images[name].getpixel((260, 200))[:3] == ImageColor.getrgb(palette["margin"])
        assert images[name].getpixel((740, 520))[:3] == ImageColor.getrgb(palette["wave"])
    # The square master feeds both the app mark and the Windows icon packager.
    (ASSETS / "FirstDraft.png").write_bytes((ASSETS / "FirstDraft-dark.png").read_bytes())
    print("Generated light and dark SVG/PNG logos; dark master copied to src/windows/assets/FirstDraft.png")


if __name__ == "__main__":
    main()

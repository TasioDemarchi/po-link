"""Generate synthetic BGRA selection frames for the T20 Gliff probe."""
import argparse
from pathlib import Path

import cairo

parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("directory", type=Path)
args = parser.parse_args()
args.directory.mkdir(parents=True, exist_ok=True)

for selected in (False, True):
    surface = cairo.ImageSurface(cairo.FORMAT_RGB24, 1690, 1370)
    context = cairo.Context(surface)
    context.set_source_rgb(0.10, 0.10, 0.12)
    context.paint()
    context.select_font_face("DejaVu Sans")
    context.set_font_size(19)
    for row in range(38):
        y = 100 + row * 30
        if selected and 8 <= row < 24:
            context.set_source_rgb(92 / 255, 59 / 255, 153 / 255)
            context.rectangle(218, y - 22, 1150, 30)
            context.fill()
        context.set_source_rgb(0.86, 0.86, 0.88)
        context.move_to(220, y)
        context.show_text(
            f"{row + 1:02d}  Synthetic selection test — "
            "The previous selection must disappear. ABC abc 1234567890."
        )
    surface.flush()
    (args.directory / f"{int(selected)}.bgra").write_bytes(surface.get_data())

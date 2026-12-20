#!/usr/bin/env python3
"""Synthetic desktop motion for H1/T4; runs in the existing Wayland session."""

import argparse
import math
import time

import gi

gi.require_version("Gtk", "4.0")
from gi.repository import GLib, Gtk


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--seconds", type=int, default=900, help="Maximum lifetime of the test window")
    args = parser.parse_args()
    if args.seconds <= 0:
        parser.error("--seconds must be positive")

    app = Gtk.Application(application_id="dev.polink.h1t4motion")
    started = time.monotonic()
    frames = 0
    last_report = started
    last_frames = 0

    def draw(_area, context, width, height):
        nonlocal frames
        phase = time.monotonic() - started
        frames += 1
        # Moving colored stripes and a grid produce changes across most of the
        # frame. Text is synthetic so no application contents are captured.
        for index in range(18):
            color = (index / 18.0 + phase * 0.21) % 1.0
            channels = (
                0.35 + 0.3 * math.sin(6.28 * color),
                0.35 + 0.3 * math.sin(6.28 * color + 2.1),
                0.35 + 0.3 * math.sin(6.28 * color + 4.2),
            )
            context.set_source_rgb(*channels)
            context.rectangle(index * width / 18, 0, width / 18 + 1, height)
            context.fill()
        context.set_source_rgba(1, 1, 1, 0.65)
        for index in range(16):
            y = (index * height / 16 + phase * 90) % max(height, 1)
            context.rectangle(0, y, width, 2)
        context.fill()
        context.set_source_rgb(0.12, 0.12, 0.16)
        context.rectangle(16, 16, min(width - 32, 520), 82)
        context.fill()
        context.set_source_rgb(0.86, 0.84, 0.73)
        context.select_font_face("monospace")
        context.set_font_size(18)
        context.move_to(30, 46)
        context.show_text("po-link H1 T4 - MOVIMIENTO SINTETICO")
        context.move_to(30, 75)
        context.show_text(f"{width}x{height} | frame {frames}")

    def tick(area, _clock):
        area.queue_draw()
        return GLib.SOURCE_CONTINUE

    def report():
        nonlocal last_report, last_frames
        now = time.monotonic()
        elapsed = now - last_report
        print(f"draws={frames - last_frames} elapsed_s={elapsed:.3f} fps={(frames - last_frames) / elapsed:.2f}", flush=True)
        last_report, last_frames = now, frames
        return GLib.SOURCE_CONTINUE

    def activate(application):
        window = Gtk.ApplicationWindow(application=application, title="po-link H1 T4 - Synthetic motion")
        area = Gtk.DrawingArea()
        area.set_draw_func(draw)
        area.add_tick_callback(tick)
        window.set_child(area)
        window.maximize()
        window.present()
        GLib.timeout_add_seconds(1, report)
        GLib.timeout_add_seconds(args.seconds, lambda: (application.quit(), GLib.SOURCE_REMOVE)[1])

    app.connect("activate", activate)
    return app.run([])


if __name__ == "__main__":
    raise SystemExit(main())

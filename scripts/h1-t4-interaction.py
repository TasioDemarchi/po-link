#!/usr/bin/env python3
"""Synthetic Wayland target for T4 resize and software interaction latency."""

import argparse
import time

import gi

gi.require_version("Gtk", "4.0")
gi.require_version("Gdk", "4.0")
from gi.repository import Gdk, GLib, Gtk


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--seconds", type=int, default=240)
    parser.add_argument("--motion", action="store_true", help="Continuously change a separate part of the window")
    args = parser.parse_args()
    app = Gtk.Application(application_id="dev.polink.h1t4interaction")
    marker_on = False
    last_drawn_marker = None

    def draw(_area, context, width, height):
        nonlocal last_drawn_marker
        if width < 1200:
            background = (0.10, 0.12, 0.85)  # tall
        elif width < 2200:
            background = (0.10, 0.75, 0.17)  # small
        elif width < 3200:
            background = (0.81, 0.12, 0.15)  # wide
        else:
            background = (0.80, 0.69, 0.10)  # maximized
        context.set_source_rgb(*background)
        context.paint()
        context.set_source_rgb(*(1.0, 1.0, 1.0) if marker_on else (0.03, 0.03, 0.03))
        context.rectangle(60, 60, 220, 220)
        context.fill()
        if marker_on != last_drawn_marker:
            print(f"draw marker={int(marker_on)} monotonic_ns={time.monotonic_ns()} wall_ns={time.time_ns()}", flush=True)
            last_drawn_marker = marker_on
        context.set_source_rgb(1, 1, 1)
        context.set_font_size(26)
        context.move_to(60, 325)
        context.show_text(f"po-link T4 | {width}x{height} | click to toggle")
        if args.motion:
            for index in range(12):
                x = (index * width / 12 + time.monotonic() * 240) % width
                context.set_source_rgb(0.20, 0.35, 0.65)
                context.rectangle(x, height * 0.70, 30, height * 0.30)
                context.fill()

    def activate(application):
        window = Gtk.ApplicationWindow(application=application, title="po-link T4 interaction")
        area = Gtk.DrawingArea()
        area.set_draw_func(draw)
        area.set_focusable(True)
        gesture = Gtk.GestureClick()
        gesture.set_button(1)

        def toggle(source):
            nonlocal marker_on
            marker_on = not marker_on
            print(f"{source} marker={int(marker_on)} monotonic_ns={time.monotonic_ns()} wall_ns={time.time_ns()}", flush=True)
            area.queue_draw()

        gesture.connect("pressed", lambda *_args: toggle("click"))
        area.add_controller(gesture)
        keys = Gtk.EventControllerKey()

        def key_pressed(_controller, keyval, _keycode, _state):
            if keyval == Gdk.KEY_space:
                toggle("key")
                return True
            return False

        keys.connect("key-pressed", key_pressed)
        window.add_controller(keys)
        if args.motion:
            def tick(widget, _clock):
                widget.queue_draw()
                return GLib.SOURCE_CONTINUE

            area.add_tick_callback(tick)
        window.set_child(area)
        window.maximize()
        window.present()
        area.grab_focus()
        GLib.timeout_add_seconds(args.seconds, lambda: (application.quit(), GLib.SOURCE_REMOVE)[1])

    app.connect("activate", activate)
    return app.run([])


if __name__ == "__main__":
    raise SystemExit(main())

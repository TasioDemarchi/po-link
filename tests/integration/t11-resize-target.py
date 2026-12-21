#!/usr/bin/env python3
"""Synthetic moving video and coordinate target for T11."""
import argparse
import json
import time
import gi

gi.require_version("Gtk", "4.0")
gi.require_version("Gdk", "4.0")
from gi.repository import Gdk, GLib, Gtk


def log(kind, **fields):
    print(json.dumps({"kind": kind, "monotonic_ns": time.monotonic_ns(), **fields}), flush=True)


def activate(app, focus_test=False):
    window = Gtk.ApplicationWindow(application=app, title="po-link T11 resize target", decorated=False)
    area = Gtk.DrawingArea(focusable=True)
    marker = False

    def draw(_area, context, width, height):
        context.set_source_rgb(0.12, 0.16, 0.22)
        context.paint()
        context.set_source_rgb(*(1.0, 1.0, 1.0) if marker else (0.0, 0.0, 0.0))
        context.rectangle(20, 20, 100, 100)
        context.fill()
        context.select_font_face("monospace")
        context.set_font_size(16)
        for index, color in enumerate(((1, 1, 1), (1, 0.2, 0.2), (0.2, 1, 0.2), (0.2, 0.5, 1))):
            context.set_source_rgb(*color)
            context.move_to(30, 150 + 24 * index)
            context.show_text(f"po-link T11 {width}x{height} | abc123 ABC")
        phase = (time.monotonic() * 0.25) % 1.0
        for index in range(16):
            context.set_source_rgb((index % 3) / 2, phase, (15-index) / 16)
            context.rectangle(index * width / 16, height * 0.7, width / 16 + 1, height * 0.3)
            context.fill()

    def toggle():
        nonlocal marker
        marker = not marker
        area.queue_draw()

    def press(gesture, count, x, y):
        log("press", button=gesture.get_current_button(), x=x, y=y, width=area.get_width(), height=area.get_height())
        area.grab_focus()
        toggle()

    def release(gesture, count, x, y):
        log("release", button=gesture.get_current_button(), x=x, y=y)

    def key_pressed(_controller, keyval, _code, _state):
        log("key", key=Gdk.keyval_name(keyval))
        toggle()
        return True

    def key_released(_controller, keyval, _code, _state):
        log("key-release", key=Gdk.keyval_name(keyval))

    def scroll(_controller, dx, dy):
        log("scroll", dx=dx, dy=dy)
        return True

    area.set_draw_func(draw)
    area.add_tick_callback(lambda widget, _clock: (widget.queue_draw(), GLib.SOURCE_CONTINUE)[1])
    gesture = Gtk.GestureClick(button=0)
    gesture.connect("pressed", press)
    gesture.connect("released", release)
    area.add_controller(gesture)
    keys = Gtk.EventControllerKey()
    keys.connect("key-pressed", key_pressed)
    window.add_controller(keys)
    if focus_test:
        keys.connect("key-released", key_released)
        motion = Gtk.EventControllerMotion()
        motion.connect("motion", lambda _controller, x, y: log("motion", x=x, y=y))
        area.add_controller(motion)
    wheel = Gtk.EventControllerScroll(flags=Gtk.EventControllerScrollFlags.BOTH_AXES | Gtk.EventControllerScrollFlags.DISCRETE)
    wheel.connect("scroll", scroll)
    area.add_controller(wheel)
    window.set_child(area)
    window.maximize()
    window.present()
    area.grab_focus()
    GLib.timeout_add_seconds(600, lambda: (app.quit(), GLib.SOURCE_REMOVE)[1])


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--focus-test", action="store_true", help="Log key releases and pointer motion for T12")
    options = parser.parse_args()
    application = Gtk.Application(application_id="dev.polink.t11resize")
    application.connect("activate", lambda app: activate(app, options.focus_test))
    raise SystemExit(application.run([]))

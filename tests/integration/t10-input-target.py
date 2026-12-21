#!/usr/bin/env python3
"""Synthetic GTK4 input target; logs only events within this test window."""
import json
import time
import gi

gi.require_version("Gtk", "4.0")
gi.require_version("Gdk", "4.0")
from gi.repository import Gdk, GLib, Gtk


def log(kind, **fields):
    print(json.dumps({"kind": kind, "monotonic_ns": time.monotonic_ns(), **fields}), flush=True)


def activate(app):
    window = Gtk.ApplicationWindow(application=app, title="po-link T10 input target", decorated=False)
    area = Gtk.DrawingArea(focusable=True)
    marker = False

    def draw(_area, context, width, height):
        context.set_source_rgb(0.12, 0.16, 0.22)
        context.paint()
        context.set_source_rgb(*(1.0, 1.0, 1.0) if marker else (0.0, 0.0, 0.0))
        context.rectangle(20, 20, 100, 100)
        context.fill()
        context.set_source_rgb(0.9, 0.9, 0.9)
        context.set_font_size(26)
        context.move_to(30, 170)
        context.show_text(f"po-link T10 input target | {width}x{height}")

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

    def scroll(_controller, dx, dy):
        log("scroll", dx=dx, dy=dy)
        return True

    area.set_draw_func(draw)
    gesture = Gtk.GestureClick(button=0)
    gesture.connect("pressed", press)
    gesture.connect("released", release)
    area.add_controller(gesture)
    keys = Gtk.EventControllerKey()
    keys.connect("key-pressed", key_pressed)
    window.add_controller(keys)
    wheel = Gtk.EventControllerScroll(flags=Gtk.EventControllerScrollFlags.BOTH_AXES | Gtk.EventControllerScrollFlags.DISCRETE)
    wheel.connect("scroll", scroll)
    area.add_controller(wheel)
    window.set_child(area)
    window.maximize()
    window.present()
    area.grab_focus()
    GLib.timeout_add_seconds(240, lambda: (app.quit(), GLib.SOURCE_REMOVE)[1])


if __name__ == "__main__":
    application = Gtk.Application(application_id="dev.polink.t10input")
    application.connect("activate", activate)
    raise SystemExit(application.run([]))

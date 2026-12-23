#!/usr/bin/python3
"""The tour's eyes and hands on Linux: it reads windows through AT-SPI, as screen readers do, and clicks through xdotool.
The same commands as tour-ui.swift, and check-ui.swift's "window" and "press". <program> is a process id or a name.

tour-ui.py window   <program>                    the tallest window's size, as 656x876
tour-ui.py titles   <program>                    its windows' titles
tour-ui.py tree     <program>                    everything in its windows
tour-ui.py has      <program> <text>             fails when nothing with this text can be used; <text> may end in *, and ^ before it means the last one
tour-ui.py click    <program> <text> mouse|press with the mouse, or a button through AT-SPI; #<n> = the n-th page of the sidebar
tour-ui.py press    <program> <text> <another>   the button, only when the other one is there too
tour-ui.py programs                              every program that shows a window
tour-ui.py green    <picture>                    how many percent of it are the green of the tour's pack in Dolphin
"""
import subprocess
import sys

import gi

gi.require_version("Atspi", "2.0")
from gi.repository import Atspi, GLib

BUTTONS = ("push button", "button")


def run(*command):
    return subprocess.run(command, capture_output=True, text=True).stdout.split()


class Thing:
    def __init__(self, element):
        self.element = element
        self.role = element.get_role_name()
        words = [element.get_name(), element.get_description()]
        text = element.get_text_iface()
        if text:  # by its class: the element itself has an older get_text, which does something else
            words.append(Atspi.Text.get_text(text, 0, min(Atspi.Text.get_character_count(text), 300)))
        self.words = [word for word in dict.fromkeys(words) if word]
        states = element.get_state_set()
        self.on = states.contains(Atspi.StateType.ENABLED) or states.contains(Atspi.StateType.SENSITIVE)
        self.showing = states.contains(Atspi.StateType.SHOWING)
        place = element.get_component_iface()
        box = place and place.get_extents(Atspi.CoordType.SCREEN)
        self.x, self.y, self.wide, self.high = (box.x, box.y, box.width, box.height) if box else (0, 0, 0, 0)

    def middle(self):
        return self.x + self.wide // 2, self.y + self.high // 2

    def __str__(self):
        notes = ("" if self.on else " off") + ("" if self.showing else " hidden")
        return f"{self.role} {self.words}{notes} @{self.x},{self.y}+{self.wide}x{self.high}"


def children(element):
    try:
        for place in range(element.get_child_count()):
            child = element.get_child_at_index(place)
            if child:
                yield child
    except GLib.Error:  # it closed in the meantime
        return


def contents(element):
    for child in children(element):
        try:
            yield Thing(child)
        except GLib.Error:
            continue
        yield from contents(child)


def find(text, things, buttons_only=False):
    usable = [thing for thing in things if thing.on and (not buttons_only or thing.role in BUTTONS)]
    if text.startswith("^"):  # a window inside the window comes after the page below it
        return find(text[1:], usable[::-1])
    if text.startswith("#"):
        # By place: a page can have radio buttons of its own (My Miis).
        pages = [thing for thing in usable if thing.role == "radio button" and thing.wide]
        left = min((thing.middle()[0] for thing in pages), default=0)
        pages = sorted((thing for thing in pages if thing.middle()[0] < left + 5), key=lambda thing: thing.middle()[1])
        found = pages[int(text[1:]) - 1:][:1]
    elif text.endswith("*"):
        found = [thing for thing in usable if any(word.startswith(text[:-1]) for word in thing.words)]
    else:
        found = [thing for thing in usable if text in thing.words]
    if not found:
        sys.exit(f"Not on screen: {text}")
    return found[0]


def press(thing, text):
    action = thing.element.get_action_iface()
    if not action or not action.get_n_actions() or not action.do_action(0):
        sys.exit(f"{text} can't be pressed")


def main(command, *rest):
    if command == "green":
        from PIL import Image

        dots = Image.open(rest[0]).convert("RGB").resize((320, 256)).tobytes()
        dots = list(zip(dots[::3], dots[1::3], dots[2::3]))
        print(sum(green > 178 and red < 128 and blue < 102 for red, green, blue in dots) * 100 // len(dots))
        return
    programs = [(program, program.get_name(), program.get_process_id()) for program in children(Atspi.get_desktop(0))]
    if command == "programs":
        print(", ".join(f"{name} ({number})" for program, name, number in programs if any(children(program))))
        return

    wanted = rest[0]
    if command == "window":  # X knows best whether a window is really there
        sizes = []
        for window in run("xdotool", "search", "--all", "--onlyvisible", "--pid", wanted, "--name", ".*"):
            size = dict(line.split("=") for line in run("xdotool", "getwindowgeometry", "--shell", window))
            if "HEIGHT" in size:
                sizes.append((int(size["HEIGHT"]), int(size["WIDTH"])))
        if not sizes:
            sys.exit("No window")
        print("{1}x{0}".format(*max(sizes)))
        return
    mine = [program for program, name, number in programs if wanted in (name, str(number))]
    if not mine:
        sys.exit(f"Not to be seen: {wanted}")
    if command == "titles":
        print("\n".join(window.get_name() for program in mine for window in children(program)))
        return
    things = [thing for program in mine for thing in contents(program)]

    if command == "tree":
        print("\n".join(map(str, things)))
    elif command == "has":
        find(rest[1], things)
        print(f"On screen: {rest[1]}")
    elif command == "click":
        text, how = rest[1:]
        thing = find(text, things, how == "press")
        x, y = thing.middle()
        if how == "press":
            press(thing, text)
        else:
            if wanted.isdigit() and run("xdotool", "getactivewindow", "getwindowpid") != [wanted]:
                for window in run("xdotool", "search", "--all", "--onlyvisible", "--pid", wanted, "--name", ".*")[:1]:
                    run("xdotool", "windowactivate", "--sync", window)
            run("xdotool", "mousemove", str(x), str(y), "sleep", "0.1", "click", "1")
        print(f"Clicked {text} ({thing.role}) at {x},{y} with {how}")
    elif command == "press":
        text, neighbor = rest[1:]
        find(neighbor, things, True)
        press(find(text, things, True), text)
        print(f"Pressed {text}")
    else:
        sys.exit(f"Unknown: {command}")


main(*sys.argv[1:])

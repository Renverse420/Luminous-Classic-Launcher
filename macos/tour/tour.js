// The tour's eyes and hands on a Mac: looks at every window of a program and clicks things with the mouse.
// <program> is a process id, or a process's name such as "System Settings".
//   osascript -l JavaScript tour.js tree  <program>
//   osascript -l JavaScript tour.js has   <program> <text>                 fails when nothing with this text can be used
//   osascript -l JavaScript tour.js click <program> <text> mouse|events    <text> may end in * and may be #<n> for the n-th radio button
//   osascript -l JavaScript tour.js click <program> <text> press           a button, through accessibility: it may be scrolled out of view
//   osascript -l JavaScript tour.js frame <program>                        the tallest window as x,y,width,height
//   osascript -l JavaScript tour.js programs                               every program that shows a window
ObjC.import("CoreGraphics");
const events = Application("System Events");

function run([command, program, text, how]) {
    if (command === "programs") {
        return events.processes().filter(process => {
            try {
                return process.windows.length > 0;
            } catch {
                return false; // it has just ended
            }
        }).map(process => process.name()).join(", ");
    }

    const wanted = /^\d+$/.test(program) ? { unixId: Number(program) } : { name: program };
    const windows = events.processes.whose(wanted)[0].windows();
    if (command === "frame") {
        const [tallest] = windows.map(window => [...window.position(), ...window.size()]).sort((a, b) => b[3] - a[3]);
        return tallest.join(",");
    }
    const elements = windows.flatMap(window => window.entireContents()).map(describe);
    if (command === "tree") {
        return elements.map(e => `${e.role} ${JSON.stringify(e.words)}${e.enabled ? "" : " off"} @${e.position}+${e.size}`).join("\n");
    }

    const usable = elements.filter(e => e.enabled && (how !== "press" || e.role === "AXButton"));
    const matches = text.endsWith("*") ? word => word.startsWith(text.slice(0, -1)) : word => word === text;
    const target = text.startsWith("#")
        ? usable.filter(e => e.role === "AXRadioButton")[Number(text.slice(1)) - 1]
        : usable.find(e => e.words.some(matches));
    if (!target) throw new Error(`Not on screen: ${text}`);
    if (command === "has") return `On screen: ${text}`;

    const [x, y] = [target.position[0] + target.size[0] / 2, target.position[1] + target.size[1] / 2];
    if (how === "press") {
        target.element.actions.byName("AXPress").perform();
    } else if (how === "events") {
        events.click({ at: [x, y] });
    } else {
        for (const type of [$.kCGEventMouseMoved, $.kCGEventLeftMouseDown, $.kCGEventLeftMouseUp]) {
            $.CGEventPost($.kCGHIDEventTap, $.CGEventCreateMouseEvent($(), type, $.CGPointMake(x, y), $.kCGMouseButtonLeft));
            delay(0.1);
        }
    }
    return `Clicked ${text} (${target.role}) at ${x},${y} with ${how}`;
}

function describe(element) {
    let all = {};
    try {
        all = element.properties(); // everything in one question
    } catch {
        for (const property of ["role", "title", "description", "value", "enabled", "position", "size"]) {
            try {
                all[property] = element[property]();
            } catch {
                // it has no such property, or it went away
            }
        }
    }
    const words = [all.title, all.description, all.value].filter(word => typeof word === "string" && word !== "");
    return { element, role: all.role, words, enabled: all.enabled === true, position: all.position || [0, 0], size: all.size || [0, 0] };
}

// Looks at the launcher's windows and presses its buttons through macOS's accessibility, for the checks on the CI's Macs:
//   osascript -l JavaScript check-ui.js window <process id>    the tallest window's size, as 656x876
//   osascript -l JavaScript check-ui.js tree <process id>      everything in its windows
//   osascript -l JavaScript check-ui.js press <process id> <button> <another button>
//       presses the button; fails unless both are there. The second one tells which question is meant: "Update" alone is
//       also the name of the version number in the sidebar.
function run([command, id, button, neighbor]) {
    const process = Application("System Events").processes.whose({ unixId: Number(id) })[0];
    const windows = process.windows();

    if (command === "window") {
        const sizes = windows.map(window => window.size()).sort((a, b) => b[1] - a[1]);
        if (sizes.length === 0) throw new Error("No window");
        return sizes[0].join("x");
    }

    const elements = windows.flatMap(window => window.entireContents()).map(describe);
    if (command === "tree") {
        return elements.map(({ role, words, enabled }) => `${role} ${JSON.stringify(words)}${enabled ? "" : " off"}`).join("\n");
    }

    const buttons = elements.filter(({ role, enabled }) => role === "AXButton" && enabled);
    const target = buttons.find(({ words }) => words.includes(button));
    if (!target || !buttons.some(({ words }) => words.includes(neighbor))) throw new Error(`No ${button} next to ${neighbor}`);
    target.element.actions.byName("AXPress").perform();
    return `Pressed ${button}`;
}

function describe(element) {
    const read = property => {
        try {
            return element[property]();
        } catch {
            return null; // it has no such property, or it went away
        }
    };
    const words = ["title", "description", "value"].map(read).filter(word => typeof word === "string" && word !== "");
    return { element, role: read("role"), words, enabled: read("enabled") === true };
}

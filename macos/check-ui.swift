// Looks at the launcher's windows and presses its buttons through macOS's accessibility, for the checks on the CI's Macs:
//   check-ui window <process id>    the tallest window's size, as 656x876
//   check-ui tree <process id>      everything in its windows
//   check-ui press <process id> <button> <another button>
//       presses the button; fails unless both are there. The second one tells which question is meant: "Update" alone is
//       also the name of the version number in the sidebar.
// AppleScript can do the same, but on an Intel Mac it needed more than a minute to look through the launcher's window.
import ApplicationServices
import Foundation

func fail(_ problem: String) -> Never {
    FileHandle.standardError.write(Data((problem + "\n").utf8))
    exit(1)
}

func attribute(_ name: String, of element: AXUIElement) -> CFTypeRef? {
    var value: CFTypeRef?
    return AXUIElementCopyAttributeValue(element, name as CFString, &value) == .success ? value : nil
}

func contents(of element: AXUIElement) -> [AXUIElement] {
    let children = attribute(kAXChildrenAttribute, of: element) as? [AXUIElement] ?? []
    return children.flatMap { [$0] + contents(of: $0) }
}

func size(of element: AXUIElement) -> CGSize {
    var result = CGSize.zero
    if let value = attribute(kAXSizeAttribute, of: element) { AXValueGetValue(value as! AXValue, .cgSize, &result) }
    return result
}

func role(of element: AXUIElement) -> String {
    attribute(kAXRoleAttribute, of: element) as? String ?? ""
}

func words(of element: AXUIElement) -> [String] {
    [kAXTitleAttribute, kAXDescriptionAttribute, kAXValueAttribute]
        .compactMap { attribute($0, of: element) as? String }
        .filter { !$0.isEmpty }
}

func isEnabled(_ element: AXUIElement) -> Bool {
    attribute(kAXEnabledAttribute, of: element) as? Bool ?? false
}

let arguments = Array(CommandLine.arguments.dropFirst())
guard arguments.count >= 2, let id = pid_t(arguments[1]) else { fail("check-ui window|tree|press <process id> ...") }
guard AXIsProcessTrusted() else { fail("macOS doesn't let this program look at other programs") }
let windows = attribute(kAXWindowsAttribute, of: AXUIElementCreateApplication(id)) as? [AXUIElement] ?? []

switch arguments[0] {
case "window":
    let sizes = windows.map { size(of: $0) }
    guard let tallest = sizes.max(by: { $0.height < $1.height }) else { fail("No window") }
    print("\(Int(tallest.width))x\(Int(tallest.height))")

case "tree":
    for element in windows.flatMap({ contents(of: $0) }) {
        print("\(role(of: element)) \(words(of: element))\(isEnabled(element) ? "" : " off")")
    }

case "press":
    guard arguments.count == 4 else { fail("check-ui press <process id> <button> <another button>") }
    let buttons = windows.flatMap { contents(of: $0) }.filter { role(of: $0) == kAXButtonRole && isEnabled($0) }
    guard let button = buttons.first(where: { words(of: $0).contains(arguments[2]) }),
        buttons.contains(where: { words(of: $0).contains(arguments[3]) })
    else { fail("No \(arguments[2]) next to \(arguments[3])") }
    let result = AXUIElementPerformAction(button, kAXPressAction as CFString)
    // "Cannot complete" also comes when the launcher is too busy with the press to answer in time.
    guard result == .success || result == .cannotComplete else { fail("\(arguments[2]) can't be pressed: \(result.rawValue)") }
    print("Pressed \(arguments[2])")

default:
    fail("Unknown: \(arguments[0])")
}

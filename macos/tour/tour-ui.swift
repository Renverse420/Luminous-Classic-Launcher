// The tour's eyes and hands on a Mac, through macOS's accessibility. (System Events can do the same, but on an Intel Mac it
// took a minute for one look at the launcher's window.) <program> is a process id, or a name such as "System Settings".
//   tour-ui tree     <program>
//   tour-ui has      <program> <text>                fails when nothing with this text can be used; <text> may end in *
//   tour-ui click    <program> <text> mouse|press    with the mouse, or a button through accessibility; #<n> = the n-th page of the sidebar
//   tour-ui fill     <program> <n> <text>            writes into the n-th text field
//   tour-ui type     <program> <n> <text>            the same with the keyboard
//   tour-ui key      <key code>                      36 = Return
//   tour-ui programs                                 every program that shows a window
//   tour-ui titles   <program>                       its windows' titles
//   tour-ui green    <picture>                       how many percent of it are the green of the tour's pack in Dolphin
import AppKit

func attribute(_ name: String, of element: AXUIElement) -> CFTypeRef? {
    var value: CFTypeRef?
    return AXUIElementCopyAttributeValue(element, name as CFString, &value) == .success ? value : nil
}

struct Thing {
    let element: AXUIElement
    let role: String
    let words: [String]
    let enabled: Bool
    let frame: CGRect

    init(_ element: AXUIElement) {
        self.element = element
        role = attribute(kAXRoleAttribute, of: element) as? String ?? ""
        words = [kAXTitleAttribute, kAXDescriptionAttribute, kAXValueAttribute]
            .compactMap { attribute($0, of: element) as? String }
            .filter { !$0.isEmpty }
        enabled = attribute(kAXEnabledAttribute, of: element) as? Bool ?? true
        var place = CGPoint.zero
        var size = CGSize.zero
        if let value = attribute(kAXPositionAttribute, of: element) { AXValueGetValue(value as! AXValue, .cgPoint, &place) }
        if let value = attribute(kAXSizeAttribute, of: element) { AXValueGetValue(value as! AXValue, .cgSize, &size) }
        frame = CGRect(origin: place, size: size)
    }
}

func windows(of id: pid_t) -> [AXUIElement] {
    let program = AXUIElementCreateApplication(id)
    AXUIElementSetMessagingTimeout(program, 5)
    return attribute(kAXWindowsAttribute, of: program) as? [AXUIElement] ?? []
}

func contents(of element: AXUIElement) -> [Thing] {
    let children = attribute(kAXChildrenAttribute, of: element) as? [AXUIElement] ?? []
    return children.flatMap { [Thing($0)] + contents(of: $0) }
}

func fail(_ message: String) -> Never {
    FileHandle.standardError.write(Data((message + "\n").utf8))
    exit(1)
}

func find(_ text: String, in things: [Thing], buttonsOnly: Bool) -> Thing {
    let usable = things.filter { $0.enabled && (!buttonsOnly || $0.role == kAXButtonRole) }
    var found: Thing?
    if text.hasPrefix("#"), let number = Int(text.dropFirst()) {
        // By place: a page can have radio buttons of its own, and they come first (My Miis).
        let buttons = usable.filter { $0.role == kAXRadioButtonRole }
        let left = buttons.map(\.frame.midX).min() ?? 0
        found = buttons.filter { $0.frame.midX < left + 5 }.sorted { $0.frame.midY < $1.frame.midY }.dropFirst(number - 1).first
    } else if text.hasSuffix("*") {
        let start = String(text.dropLast())
        found = usable.first { thing in thing.words.contains { $0.hasPrefix(start) } }
    } else {
        found = usable.first { $0.words.contains(text) }
    }
    guard let thing = found else { fail("Not on screen: \(text)") }
    return thing
}

func textField(_ number: String, in things: [Thing]) -> AXUIElement {
    let fields = things.filter { $0.role == kAXTextFieldRole }
    guard let place = Int(number), place >= 1, place <= fields.count else { fail("No text field \(number)") }
    let field = fields[place - 1].element
    AXUIElementSetAttributeValue(field, kAXFocusedAttribute as CFString, kCFBooleanTrue)
    usleep(300_000)
    return field
}

let arguments = Array(CommandLine.arguments.dropFirst())
if !AXIsProcessTrusted() { fail("macOS doesn't let this program look at other programs") }
let running = NSWorkspace.shared.runningApplications

if arguments.first == "programs" {
    print(running.filter { !windows(of: $0.processIdentifier).isEmpty }.compactMap { $0.localizedName }.joined(separator: ", "))
    exit(0)
}
if arguments.first == "key", let code = arguments.dropFirst().first.flatMap({ CGKeyCode($0) }) {
    for down in [true, false] {
        CGEvent(keyboardEventSource: nil, virtualKey: code, keyDown: down)?.post(tap: .cghidEventTap)
        usleep(50_000)
    }
    print("Pressed key \(code)")
    exit(0)
}
if arguments.first == "green" {
    guard let data = FileManager.default.contents(atPath: arguments[1]), let picture = NSBitmapImageRep(data: data) else { fail("No picture") }
    var (green, all) = (0, 0)
    for y in stride(from: 0, to: picture.pixelsHigh, by: 4) {
        for x in stride(from: 0, to: picture.pixelsWide, by: 4) {
            all += 1
            if let color = picture.colorAt(x: x, y: y), color.greenComponent > 0.7, color.redComponent < 0.5, color.blueComponent < 0.4 { green += 1 }
        }
    }
    print(green * 100 / all)
    exit(0)
}
if arguments.count < 2 { fail("tour-ui tree|has|click|fill|type <program> ...") }
let program = arguments[1]
guard let id = pid_t(program) ?? running.first(where: { $0.localizedName == program })?.processIdentifier else {
    fail("Not running: \(program)")
}
if arguments[0] == "titles" {
    print(windows(of: id).compactMap { attribute(kAXTitleAttribute, of: $0) as? String }.joined(separator: "\n"))
    exit(0)
}
let things = windows(of: id).flatMap { contents(of: $0) }

switch arguments[0] {
case "tree":
    for thing in things {
        let (place, size) = (thing.frame.origin, thing.frame.size)
        print("\(thing.role) \(thing.words)\(thing.enabled ? "" : " off") @\(Int(place.x)),\(Int(place.y))+\(Int(size.width))x\(Int(size.height))")
    }
case "has":
    _ = find(arguments[2], in: things, buttonsOnly: false)
    print("On screen: \(arguments[2])")
case "click":
    let press = arguments[3] == "press"
    let thing = find(arguments[2], in: things, buttonsOnly: press)
    let middle = CGPoint(x: thing.frame.midX, y: thing.frame.midY)
    if press {
        let result = AXUIElementPerformAction(thing.element, kAXPressAction as CFString)
        // "Cannot complete" also comes when the program is too busy with the press to answer in time.
        if result != .success && result != .cannotComplete { fail("\(arguments[2]) can't be pressed: \(result.rawValue)") }
    } else {
        for kind in [CGEventType.mouseMoved, .leftMouseDown, .leftMouseUp] {
            CGEvent(mouseEventSource: nil, mouseType: kind, mouseCursorPosition: middle, mouseButton: .left)?.post(tap: .cghidEventTap)
            usleep(100_000)
        }
    }
    print("Clicked \(arguments[2]) (\(thing.role)) at \(Int(middle.x)),\(Int(middle.y)) with \(arguments[3])")
case "fill":
    let result = AXUIElementSetAttributeValue(textField(arguments[2], in: things), kAXValueAttribute as CFString, arguments[3] as CFString)
    if result != .success { fail("Text field \(arguments[2]) can't be filled: \(result.rawValue)") }
    print("Filled text field \(arguments[2])")
case "type":
    _ = textField(arguments[2], in: things)
    for var letter in arguments[3].utf16 {
        for down in [true, false] {
            let key = CGEvent(keyboardEventSource: nil, virtualKey: 0, keyDown: down)
            key?.keyboardSetUnicodeString(stringLength: 1, unicodeString: &letter)
            key?.post(tap: .cghidEventTap)
            usleep(20_000)
        }
    }
    print("Typed into text field \(arguments[2])")
default:
    fail("Unknown: \(arguments[0])")
}

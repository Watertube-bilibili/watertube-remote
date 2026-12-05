import Foundation
import AppKit
import CoreGraphics

final class PrivacyOverlayWindow: NSWindow {
    var onDismiss: (() -> Void)?

    override var canBecomeKey: Bool { true }
    override var canBecomeMain: Bool { true }

    override func keyDown(with event: NSEvent) {
        if event.keyCode == 53 { // Escape
            onDismiss?()
            return
        }
        super.keyDown(with: event)
    }
}

final class AnnotateView: NSView {
    struct Stroke {
        var points: [CGPoint]
        var color: NSColor
        var width: CGFloat
        var laser: Bool
        var createdAt: Date
    }

    var strokes: [Stroke] = []

    override func draw(_ dirtyRect: NSRect) {
        super.draw(dirtyRect)
        for st in strokes {
            guard st.points.count >= 2 else { continue }
            st.color.setStroke()
            let path = NSBezierPath()
            path.lineWidth = st.width
            path.lineCapStyle = .round
            path.lineJoinStyle = .round
            let w = bounds.width
            let h = bounds.height
            path.move(to: CGPoint(x: st.points[0].x * w, y: (1.0 - st.points[0].y) * h))
            for pt in st.points.dropFirst() {
                path.line(to: CGPoint(x: pt.x * w, y: (1.0 - pt.y) * h))
            }
            path.stroke()
        }
    }
}

final class HostDelegate: NSObject, NSApplicationDelegate {
    private var privacyWindow: PrivacyOverlayWindow?
    private var annotateWindow: NSWindow?
    private var annotateView: AnnotateView?
    private var laserTimer: Timer?

    func applicationDidFinishLaunching(_ notification: Notification) {
        laserTimer = Timer.scheduledTimer(withTimeInterval: 0.15, repeats: true) { [weak self] _ in
            guard let self = self, let av = self.annotateView else { return }
            let now = Date()
            let before = av.strokes.count
            av.strokes.removeAll { $0.laser && now.timeIntervalSince($0.createdAt) > 1.6 }
            if av.strokes.count != before {
                av.needsDisplay = true
            }
        }

        DispatchQueue.global(qos: .userInteractive).async { [weak self] in
            self?.readStdinLoop()
        }
    }

    private func writeJson(_ obj: [String: Any]) {
        guard let data = try? JSONSerialization.data(withJSONObject: obj),
              var str = String(data: data, encoding: .utf8) else { return }
        str.append("\n")
        if let out = str.data(using: .utf8) {
            FileHandle.standardOutput.write(out)
        }
    }

    private func readStdinLoop() {
        while let line = readLine(strippingNewline: true) {
            let trimmed = line.trimmingCharacters(in: .whitespacesAndNewlines)
            if trimmed.isEmpty { continue }
            guard let data = trimmed.data(using: .utf8),
                  let dict = (try? JSONSerialization.jsonObject(with: data)) as? [String: Any] else {
                continue
            }
            DispatchQueue.main.async { [weak self] in
                self?.dispatch(dict)
            }
        }
        DispatchQueue.main.async {
            NSApp.terminate(nil)
        }
    }

    private func getScreen(_ idx: Int) -> NSScreen {
        let list = NSScreen.screens
        if idx >= 0 && idx < list.count { return list[idx] }
        return NSScreen.main ?? list[0]
    }

    private func normalizedToCGPoint(x: Double, y: Double, monitorIndex: Int) -> CGPoint {
        let scr = getScreen(monitorIndex)
        let primaryHeight = NSScreen.screens.first?.frame.height ?? scr.frame.height
        let f = scr.frame
        let px = f.origin.x + CGFloat(max(0.0, min(1.0, x))) * max(1, f.width - 1)
        let pyAppKit = f.origin.y + (1.0 - CGFloat(max(0.0, min(1.0, y)))) * max(1, f.height - 1)
        let pyCG = primaryHeight - pyAppKit
        return CGPoint(x: px, y: pyCG)
    }

    private func mapWinVkToMacKeyCode(_ vk: Int) -> CGKeyCode? {
        let map: [Int: CGKeyCode] = [
            0x08: 51, 0x09: 48, 0x0D: 36, 0x10: 56, 0x11: 59, 0x12: 58,
            0x1B: 53, 0x20: 49, 0x25: 123, 0x26: 126, 0x27: 124, 0x28: 125,
            0x2E: 117, 0x5B: 55,
            0x41: 0, 0x42: 11, 0x43: 8, 0x44: 2, 0x45: 14, 0x46: 3, 0x47: 5,
            0x48: 4, 0x49: 34, 0x4A: 38, 0x4B: 40, 0x4C: 37, 0x4D: 46, 0x4E: 45,
            0x4F: 31, 0x50: 35, 0x51: 12, 0x52: 15, 0x53: 1, 0x54: 17, 0x55: 32,
            0x56: 9, 0x57: 13, 0x58: 7, 0x59: 16, 0x5A: 6,
            0x30: 29, 0x31: 18, 0x32: 19, 0x33: 20, 0x34: 21, 0x35: 23,
            0x36: 22, 0x37: 26, 0x38: 28, 0x39: 25
        ]
        return map[vk]
    }

    private func dispatch(_ cmd: [String: Any]) {
        let type = cmd["type"] as? String ?? ""
        let reqId = cmd["id"]

        switch type {
        case "monitors":
            var list: [[String: Any]] = []
            for (i, s) in NSScreen.screens.enumerated() {
                list.append([
                    "index": i,
                    "name": "Display \(i + 1)",
                    "x": Int(s.frame.origin.x),
                    "y": Int(s.frame.origin.y),
                    "width": Int(s.frame.width),
                    "height": Int(s.frame.height),
                    "primary": i == 0
                ])
            }
            if let rid = reqId {
                writeJson(["ok": true, "id": rid, "monitors": list])
            }

        case "move":
            let nx = cmd["x"] as? Double ?? 0.5
            let ny = cmd["y"] as? Double ?? 0.5
            let mon = cmd["monitor"] as? Int ?? 0
            let pt = normalizedToCGPoint(x: nx, y: ny, monitorIndex: mon)
            CGEvent(mouseEventSource: nil, mouseType: .mouseMoved, mouseCursorPosition: pt, mouseButton: .left)?.post(tap: .cghidEventTap)

        case "mouse":
            let nx = cmd["x"] as? Double ?? -1
            let ny = cmd["y"] as? Double ?? -1
            let mon = cmd["monitor"] as? Int ?? 0
            let btnStr = cmd["button"] as? String ?? "left"
            let action = cmd["action"] as? String ?? "click"
            let pt = nx >= 0 && ny >= 0
                ? normalizedToCGPoint(x: nx, y: ny, monitorIndex: mon)
                : (CGEvent(source: nil)?.location ?? CGPoint(x: 100, y: 100))

            let (downType, upType, cgBtn): (CGEventType, CGEventType, CGMouseButton) = {
                if btnStr == "right" { return (.rightMouseDown, .rightMouseUp, .right) }
                if btnStr == "middle" { return (.otherMouseDown, .otherMouseUp, .center) }
                return (.leftMouseDown, .leftMouseUp, .left)
            }()

            if action == "down" {
                CGEvent(mouseEventSource: nil, mouseType: downType, mouseCursorPosition: pt, mouseButton: cgBtn)?.post(tap: .cghidEventTap)
            } else if action == "up" {
                CGEvent(mouseEventSource: nil, mouseType: upType, mouseCursorPosition: pt, mouseButton: cgBtn)?.post(tap: .cghidEventTap)
            } else {
                CGEvent(mouseEventSource: nil, mouseType: downType, mouseCursorPosition: pt, mouseButton: cgBtn)?.post(tap: .cghidEventTap)
                CGEvent(mouseEventSource: nil, mouseType: upType, mouseCursorPosition: pt, mouseButton: cgBtn)?.post(tap: .cghidEventTap)
            }

        case "wheel":
            let dy = Int32((cmd["dy"] as? Int ?? 0) / 12)
            let dx = Int32((cmd["dx"] as? Int ?? 0) / 12)
            CGEvent(scrollWheelEvent2Source: nil, units: .line, wheelCount: 2, wheel1: dy, wheel2: dx, wheel3: 0)?.post(tap: .cghidEventTap)

        case "key":
            let vk = cmd["vk"] as? Int ?? 0
            let keyUp = (cmd["action"] as? String ?? "down") == "up"
            if let code = mapWinVkToMacKeyCode(vk) {
                CGEvent(keyboardEventSource: nil, virtualKey: code, keyDown: !keyUp)?.post(tap: .cghidEventTap)
            }

        case "releaseAll":
            for code: CGKeyCode in [56, 59, 58, 55] {
                CGEvent(keyboardEventSource: nil, virtualKey: code, keyDown: false)?.post(tap: .cghidEventTap)
            }

        case "mute":
            let enable = cmd["enable"] as? Bool ?? false
            let proc = Process()
            proc.executableURL = URL(fileURLWithPath: "/usr/bin/osascript")
            proc.arguments = ["-e", "set volume output muted \(enable ? "true" : "false")"]
            try? proc.run()
            if let rid = reqId {
                writeJson(["ok": true, "id": rid, "muted": enable])
            }

        case "privacy":
            let enable = cmd["enable"] as? Bool ?? false
            let mon = cmd["monitor"] as? Int ?? 0
            setPrivacy(enable: enable, monitorIndex: mon)
            if let rid = reqId {
                writeJson(["ok": true, "id": rid])
            }

        case "annotate":
            let action = cmd["action"] as? String ?? "stroke"
            let mon = cmd["monitor"] as? Int ?? 0
            if action == "clear" {
                annotateView?.strokes.removeAll()
                annotateView?.needsDisplay = true
                return
            }
            if annotateWindow == nil {
                let scr = getScreen(mon)
                let win = NSWindow(contentRect: scr.frame, styleMask: [.borderless], backing: .buffered, defer: false)
                win.level = .screenSaver
                win.backgroundColor = .clear
                win.isOpaque = false
                win.ignoresMouseEvents = true
                let view = AnnotateView(frame: NSRect(origin: .zero, size: scr.frame.size))
                win.contentView = view
                win.orderFrontRegardless()
                annotateWindow = win
                annotateView = view
            }
            if let ptsRaw = cmd["points"] as? [[String: Any]], let av = annotateView {
                let pts = ptsRaw.map { CGPoint(x: $0["x"] as? Double ?? 0, y: $0["y"] as? Double ?? 0) }
                let laser = cmd["laser"] as? Bool ?? false
                let color: NSColor = laser ? .systemRed : .systemBlue
                let width = CGFloat(cmd["width"] as? Double ?? 4.0)
                av.strokes.append(AnnotateView.Stroke(points: pts, color: color, width: width, laser: laser, createdAt: Date()))
                av.needsDisplay = true
            }

        case "ping":
            if let rid = reqId {
                writeJson(["ok": true, "id": rid, "pong": true])
            }

        default:
            break
        }
    }

    private func setPrivacy(enable: Bool, monitorIndex: Int) {
        privacyWindow?.close()
        privacyWindow = nil
        guard enable else { return }

        let scr = getScreen(monitorIndex)
        let win = PrivacyOverlayWindow(contentRect: scr.frame, styleMask: [.borderless], backing: .buffered, defer: false)
        win.level = .screenSaver
        win.sharingType = .none
        win.backgroundColor = NSColor(calibratedRed: 0.03, green: 0.05, blue: 0.11, alpha: 1.0)
        win.onDismiss = { [weak self] in
            self?.setPrivacy(enable: false, monitorIndex: monitorIndex)
        }

        let label = NSTextField(labelWithString: "WaterTube Remote · 远控隐私遮罩已开启（按 Esc 立即退出）")
        label.textColor = .white
        label.font = NSFont.systemFont(ofSize: 18, weight: .semibold)
        label.alignment = .center
        label.frame = NSRect(x: 40, y: scr.frame.height / 2, width: scr.frame.width - 80, height: 34)
        win.contentView?.addSubview(label)
        win.makeKeyAndOrderFront(nil)
        privacyWindow = win
    }
}

let app = NSApplication.shared
app.setActivationPolicy(.accessory)
let delegate = HostDelegate()
app.delegate = delegate
app.run()

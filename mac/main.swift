// Clicker Spotlight: hold the clicker's Mute button to dim the screen around where you point.
//
// Mute sends "consumer" usage 0xE2 on the clicker's mouse-side interface: report 1 carries the
// usage while held and 0 on release. So the sound doesn't mute too, macOS is told to treat Mute from
// this one device as usage 0x223, which it ignores. We still see the original. Other keyboards are unaffected.
// Only that interface is opened; the clicker's keyboard side and the Mac keyboard are never read.
// While held, a click-through dark overlay with a soft hole follows the pointer.
import AppKit
import IOKit.hid
import IOKit.hidsystem
import ServiceManagement

let vendorID = 0x4037, productID = 0x2804
let muteButton = 0xE2, ignoredButton = 0x223

/// One overlay per display. Only the display being pointed at dims, so presenter notes stay readable.
final class Overlay {
    let screen: NSScreen
    let window: NSWindow
    let gradient = CAGradientLayer()

    init(screen: NSScreen) {
        self.screen = screen
        window = NSWindow(contentRect: screen.frame, styleMask: .borderless, backing: .buffered, defer: false)
        window.setFrame(screen.frame, display: false)
        window.isOpaque = false
        window.backgroundColor = .clear
        window.hasShadow = false
        window.ignoresMouseEvents = true
        window.isReleasedWhenClosed = false
        window.level = .screenSaver
        window.collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary, .stationary, .ignoresCycle]
        let view = NSView(frame: NSRect(origin: .zero, size: screen.frame.size))
        view.wantsLayer = true
        view.layer?.masksToBounds = true
        view.layer?.addSublayer(gradient)
        window.contentView = view
        gradient.type = .radial
        gradient.startPoint = CGPoint(x: 0.5, y: 0.5)
        gradient.endPoint = CGPoint(x: 1, y: 1)
        gradient.opacity = 0
    }

    func style(dim: Double, size: Double) {
        CATransaction.begin(); CATransaction.setDisableActions(true)
        // Big enough to cover the display wherever the hole is.
        let side = 2.2 * max(screen.frame.width, screen.frame.height)
        gradient.bounds = CGRect(x: 0, y: 0, width: side, height: side)
        let radius = screen.frame.height * size / 2 / (side / 2)
        let dark = NSColor.black.withAlphaComponent(dim).cgColor
        let clear = NSColor.black.withAlphaComponent(0).cgColor
        gradient.colors = [clear, clear, dark, dark]
        gradient.locations = [0, NSNumber(value: radius * 0.85), NSNumber(value: radius * 1.12), 1]
        CATransaction.commit()
    }

    func move(to p: CGPoint) {
        CATransaction.begin(); CATransaction.setDisableActions(true)
        gradient.position = CGPoint(x: p.x - screen.frame.minX, y: p.y - screen.frame.minY)
        CATransaction.commit()
    }

    func fade(to value: Float) {
        guard gradient.opacity != value else { return }
        CATransaction.begin(); CATransaction.setAnimationDuration(value > 0 ? 0.15 : 0.2)
        gradient.opacity = value
        CATransaction.commit()
    }
}

final class App: NSObject, NSApplicationDelegate {
    let defaults = UserDefaults.standard
    var status: NSStatusItem!
    var overlays: [Overlay] = []
    var timer: Timer?
    var point = CGPoint.zero
    var generation = 0
    var connected = 0
    var hid: IOHIDManager!
    let eventSystem = IOHIDEventSystemClientCreateSimpleClient(kCFAllocatorDefault)
    var held = false
    var canRead = true
    let dims: [(String, Double)] = [("Light", 0.5), ("Medium", 0.65), ("Strong", 0.8)]
    let sizes: [(String, Double)] = [("Small", 0.2), ("Medium", 0.3), ("Large", 0.45)]

    func applicationDidFinishLaunching(_ n: Notification) {
        defaults.register(defaults: ["dim": 0.65, "size": 0.3])
        status = NSStatusBar.system.statusItem(withLength: NSStatusItem.squareLength)
        status.button?.image = NSImage(systemSymbolName: "flashlight.on.fill", accessibilityDescription: "Clicker Spotlight")
        NotificationCenter.default.addObserver(self, selector: #selector(screensChanged),
            name: NSApplication.didChangeScreenParametersNotification, object: nil)
        watchClicker()
        buildMenu()
        if CommandLine.arguments.contains("--preview") { preview() }
    }

    // MARK: clicker

    func watchClicker() {
        hid = IOHIDManagerCreate(kCFAllocatorDefault, 0)
        IOHIDManagerSetDeviceMatching(hid, [kIOHIDVendorIDKey: vendorID, kIOHIDProductIDKey: productID,
            kIOHIDPrimaryUsagePageKey: kHIDPage_GenericDesktop, kIOHIDPrimaryUsageKey: kHIDUsage_GD_Mouse] as CFDictionary)
        let me = Unmanaged.passUnretained(self).toOpaque()
        IOHIDManagerRegisterDeviceMatchingCallback(hid, { ctx, _, _, _ in
            let app = Unmanaged<App>.fromOpaque(ctx!).takeUnretainedValue()
            app.connected += 1
            // The matching event service can appear a moment after the device does.
            for delay in [0, 0.5, 2, 5] { DispatchQueue.main.asyncAfter(deadline: .now() + delay) { app.silenceMute(true) } }
            app.buildMenu()
        }, me)
        IOHIDManagerRegisterDeviceRemovalCallback(hid, { ctx, _, _, _ in
            let app = Unmanaged<App>.fromOpaque(ctx!).takeUnretainedValue()
            app.connected = max(0, app.connected - 1)
            app.setHeld(false)   // unplugged mid-hold: never leave the screen dark
            app.buildMenu()
        }, me)
        IOHIDManagerRegisterInputReportCallback(hid, { ctx, _, _, _, id, bytes, length in
            guard id == 1, length >= 3 else { return }
            let usage = Int(bytes[1]) | Int(bytes[2]) << 8
            Unmanaged<App>.fromOpaque(ctx!).takeUnretainedValue().setHeld(usage == muteButton)
        }, me)
        IOHIDManagerScheduleWithRunLoop(hid, CFRunLoopGetMain(), CFRunLoopMode.commonModes.rawValue)
        let result = IOHIDManagerOpen(hid, 0)
        canRead = result == kIOReturnSuccess
        NSLog("Clicker Spotlight: open=0x%X access=%d", UInt32(bitPattern: result),
              IOHIDCheckAccess(kIOHIDRequestTypeListenEvent).rawValue)
    }

    /// Stops the clicker's Mute from muting the Mac, or gives it back when the app quits.
    func silenceMute(_ on: Bool) {
        let map = on ? [[kIOHIDKeyboardModifierMappingSrcKey: 0xC_0000_0000 | muteButton,
                         kIOHIDKeyboardModifierMappingDstKey: 0xC_0000_0000 | ignoredButton]] : []
        for s in IOHIDEventSystemClientCopyServices(eventSystem) as? [IOHIDServiceClient] ?? []
        where IOHIDServiceClientCopyProperty(s, kIOHIDVendorIDKey as CFString) as? Int == vendorID
            && IOHIDServiceClientCopyProperty(s, kIOHIDProductIDKey as CFString) as? Int == productID
            && IOHIDServiceClientConformsTo(s, UInt32(kHIDPage_Consumer), UInt32(kHIDUsage_Csmr_ConsumerControl)) != 0 {
            IOHIDServiceClientSetProperty(s, kIOHIDUserKeyUsageMapKey as CFString, map as CFArray)
        }
    }

    func applicationWillTerminate(_ n: Notification) { silenceMute(false) }

    func setHeld(_ on: Bool) {
        guard on != held else { return }
        held = on
        if on { show() } else { hide() }
    }

    @objc func openPrivacySettings() {
        NSWorkspace.shared.open(URL(string: "x-apple.systempreferences:com.apple.preference.security?Privacy_ListenEvent")!)
    }

    // MARK: spotlight

    @objc func screensChanged() { if timer != nil { buildOverlays() } }

    /// Always new windows, never reused ones. When any app leaves full screen, macOS moves our hidden
    /// windows to the desktop and drops them from every full-screen space, so a reused window would
    /// open where nobody can see it.
    func buildOverlays() {
        closeOverlays()
        overlays = NSScreen.screens.map { Overlay(screen: $0) }
        for o in overlays {
            o.style(dim: defaults.double(forKey: "dim"), size: defaults.double(forKey: "size"))
            o.window.orderFrontRegardless()
        }
    }

    func closeOverlays() {
        overlays.forEach { $0.window.close() }
        overlays = []
    }

    func show() {
        generation += 1
        point = NSEvent.mouseLocation
        buildOverlays()
        tick()
        timer?.invalidate()
        let t = Timer(timeInterval: 1.0 / 120, repeats: true) { [weak self] _ in self?.tick() }
        RunLoop.main.add(t, forMode: .common)
        timer = t
    }

    func tick() {
        // Switched to another full-screen app mid-hold and got left behind: follow.
        if overlays.contains(where: { !$0.window.isOnActiveSpace }) { buildOverlays() }
        // Glide a little towards the pointer so hand shake doesn't make the circle jitter.
        let target = NSEvent.mouseLocation
        point.x += (target.x - point.x) * 0.3
        point.y += (target.y - point.y) * 0.3
        for o in overlays {
            o.move(to: point)
            o.fade(to: NSMouseInRect(target, o.screen.frame, false) ? 1 : 0)
        }
    }

    func hide() {
        timer?.invalidate(); timer = nil
        generation += 1
        let g = generation
        overlays.forEach { $0.fade(to: 0) }
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.3) { [weak self] in
            guard let self, self.generation == g else { return }
            self.closeOverlays()
        }
    }

    // MARK: menu

    func buildMenu() {
        let menu = NSMenu()
        menu.addItem(withTitle: connected > 0 ? "Clicker connected: hold Mute" : "Clicker not connected", action: nil, keyEquivalent: "")
        if !canRead {
            let i = NSMenuItem(title: "Allow Input Monitoring, then reopen…", action: #selector(openPrivacySettings), keyEquivalent: "")
            i.target = self
            menu.addItem(i)
        }
        menu.addItem(.separator())
        for (title, key, options) in [("Dimming", "dim", dims), ("Circle size", "size", sizes)] {
            let sub = NSMenu()
            for (name, value) in options {
                let i = NSMenuItem(title: name, action: #selector(pick(_:)), keyEquivalent: "")
                i.target = self
                i.representedObject = [key, value] as [Any]
                i.state = abs(defaults.double(forKey: key) - value) < 0.001 ? .on : .off
                sub.addItem(i)
            }
            let parent = NSMenuItem(title: title, action: nil, keyEquivalent: "")
            parent.submenu = sub
            menu.addItem(parent)
        }
        let p = NSMenuItem(title: "Preview for 3 seconds", action: #selector(preview), keyEquivalent: "")
        p.target = self
        menu.addItem(p)
        menu.addItem(.separator())
        let l = NSMenuItem(title: "Open at login", action: #selector(toggleLogin), keyEquivalent: "")
        l.target = self
        l.state = SMAppService.mainApp.status == .enabled ? .on : .off
        menu.addItem(l)
        menu.addItem(NSMenuItem(title: "Quit", action: #selector(NSApplication.terminate(_:)), keyEquivalent: "q"))
        status.menu = menu
    }

    @objc func pick(_ i: NSMenuItem) {
        guard let v = i.representedObject as? [Any], let key = v[0] as? String else { return }
        defaults.set(v[1], forKey: key)
        buildMenu()
    }

    @objc func preview() {
        show()
        let g = generation
        DispatchQueue.main.asyncAfter(deadline: .now() + 3) { if self.generation == g { self.hide() } }
    }

    @objc func toggleLogin() {
        do {
            if SMAppService.mainApp.status == .enabled { try SMAppService.mainApp.unregister() }
            else { try SMAppService.mainApp.register() }
        } catch { NSAlert(error: error).runModal() }
        buildMenu()
    }
}

let app = NSApplication.shared
let delegate = App()
app.delegate = delegate
app.setActivationPolicy(.accessory)
app.run()

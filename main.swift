import AppKit
import WebKit
import AVFoundation
import CoreImage
import Metal
import Carbon.HIToolbox
import UniformTypeIdentifiers
import ScreenCaptureKit

// MARK: - 常量

let kSignature = OSType(0x4D4F5955) // 'MOYU'
let kOpacityStep: CGFloat = 0.05
let kDefaultOpacity: CGFloat = 0.25
let kNoticeAlpha: CGFloat = 0.92
let kDefaultMuted = true
let kDefaultGhost = true
let kDefaultDisplayMode = 1 // 0 原色 1 线稿 2 灰度隐身

// 侧边可收起微圆点栏（Edge Dot Dock）
let kEdgeDockWidth: CGFloat = 22
let kEdgeDockDotHeight: CGFloat = 22
let kEdgeDockActionCount = 7
let kEdgeDockActionRowHeight: CGFloat = 22
let kEdgeDockActionButtonSize: CGFloat = 20
let kEdgeDockDragThreshold: CGFloat = 3
let kEdgeDockMaxVisibleMarks = 8
let kMaxSavedMarks = 12
let kSavedMarksDefaultsKey = "savedMarks"

/// 收藏的站点 / 本地视频 / 本地小说
struct SavedMark: Codable, Equatable {
    var target: String   // 网页 URL 字符串或本地文件路径
    var title: String
    var badge: String    // 1 字符极简徽标
    var sourceKind: String // "web" / "video" / "novel"
    var sceneMode: Int   // 收藏时的场景 rawValue
}

enum SceneMode: Int, CaseIterable {
    case shortVideo = 1 // 短视频模式
    case video = 2      // 视频模式（横屏）
    case novel = 3      // 小说模式（纯净文字 / 本地 txt）
    case news = 4       // 新闻模式（图片灰度淡化 + 定时静默刷新）

    var title: String {
        switch self {
        case .shortVideo: return "短视频"
        case .video: return "视频"
        case .novel: return "小说"
        case .news: return "新闻"
        }
    }

    var defaultSize: CGSize {
        switch self {
        case .shortVideo: return CGSize(width: 380, height: 644)
        case .video: return CGSize(width: 520, height: 293)
        case .novel: return CGSize(width: 420, height: 260)
        case .news: return CGSize(width: 460, height: 520)
        }
    }

    var defaultDisplayMode: Int {
        switch self {
        case .shortVideo: return 1
        case .video: return 2
        case .novel: return 0
        case .news: return 0
        }
    }

    var defaultOpacity: CGFloat {
        switch self {
        case .shortVideo: return 0.25
        case .video: return 0.35
        case .novel: return 0.55
        case .news: return 0.45
        }
    }
}

enum HotKey: UInt32 {
    case showHide = 1
    case clickThrough = 2
    case opacityDown = 3
    case opacityUp = 4
    case clipboard = 5
    case mute = 6
    case ghost = 7
    case loginMode = 8
    case playPause = 9
    case nextItem = 10
    case prevItem = 11
    case scene1 = 12
    case scene2 = 13
    case scene3 = 14
    case scene4 = 15
    case smartFocus = 16
    case mimicSample = 17
}

func log(_ message: String) {
    FileHandle.standardError.write(("[stealth] \(message)\n").data(using: .utf8)!)
}

// MARK: - 视图/窗口子类

final class OverlayWindow: NSWindow {
    override var canBecomeKey: Bool { true }
    override var canBecomeMain: Bool { true }
}

/// 顶部细条：按住拖动整个窗口。不抢内容区的点击，只在 24pt 高内生效。
final class DragStripView: NSView {
    override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }
    override func mouseDown(with event: NSEvent) {
        window?.performDrag(with: event)
    }
}

/// 窗口内悬浮胶囊 HUD：无焦点、完全鼠标穿透、不抢激活。
final class HudPanel: NSPanel {
    override var canBecomeKey: Bool { false }
    override var canBecomeMain: Bool { false }
}

/// 侧边小点面板：不抢键盘焦点、不激活 App，主窗口穿透时小点依然随时可点。
final class EdgeDockPanel: NSPanel {
    override var canBecomeKey: Bool { false }
    override var canBecomeMain: Bool { false }
}

/// 侧边可收起微圆点栏视图：
/// 收起态只显示最顶部一颗极淡小圆点；单击切换展开/收起下方 7 颗圆形微按钮；
/// 最底部第 7 颗按钮可在主列侧面展开第二列 Mark 微圆点（最上面是 + 加号）；
/// 按住拖动超过 3pt 则丝滑拖动整个主窗口，绝不误触展开/收起。
final class EdgeDockView: NSView {
    private enum HitTarget: Equatable {
        case main
        case action(Int) // 1...kEdgeDockActionCount
        case addMark
        case mark(Int)
    }

    var onDrag: ((CGSize) -> Void)?
    var onDragEnd: (() -> Void)?
    var onMainDotClick: (() -> Void)?
    var onAction: ((Int) -> Void)?  // 1...6
    var onAddMark: (() -> Void)?
    var onMarkClick: ((Int) -> Void)?
    var onMarkRightClick: ((Int, NSPoint) -> Void)?

    var interactiveActive = false {
        didSet {
            guard oldValue != interactiveActive else { return }
            needsDisplay = true
            refreshTooltip()
        }
    }
    var muted = true {
        didSet {
            guard oldValue != muted else { return }
            needsDisplay = true
            refreshTooltip()
        }
    }
    var mimicActive = false {
        didSet {
            guard oldValue != mimicActive else { return }
            needsDisplay = true
        }
    }
    var mimicColor = NSColor(calibratedRed: 0.16, green: 0.18, blue: 0.22, alpha: 1.0) {
        didSet { needsDisplay = true }
    }
    var actionSymbols: [String] = [] {
        didSet { needsDisplay = true }
    }
    var actionTooltips: [String] = [] {
        didSet { refreshTooltip() }
    }
    var mainTooltip: String = "" {
        didSet { refreshTooltip() }
    }
    var markDockExpanded = false {
        didSet {
            guard oldValue != markDockExpanded else { return }
            if let w = window { w.invalidateCursorRects(for: self) }
            needsDisplay = true
            refreshTooltip()
        }
    }
    var markColumnOnLeft = false {
        didSet {
            guard oldValue != markColumnOnLeft else { return }
            if let w = window { w.invalidateCursorRects(for: self) }
            needsDisplay = true
        }
    }
    var markBadges: [String] = [] {
        didSet {
            if let w = window { w.invalidateCursorRects(for: self) }
            needsDisplay = true
        }
    }
    var markAddTooltip: String = "" {
        didSet { refreshTooltip() }
    }
    var markTooltips: [String] = [] {
        didSet { refreshTooltip() }
    }
    var activeMarkIndex: Int? {
        didSet {
            guard oldValue != activeMarkIndex else { return }
            needsDisplay = true
        }
    }
    var isExpanded = false {
        didSet {
            guard oldValue != isExpanded else { return }
            if let w = window { w.invalidateCursorRects(for: self) }
            needsDisplay = true
            refreshTooltip()
        }
    }

    var actionButtonCount: Int { kEdgeDockActionCount }
    var visibleActionButtonCount: Int { isExpanded ? kEdgeDockActionCount : 0 }
    var visibleDotCount: Int { 1 + visibleActionButtonCount }
    /// 第二列可见圆点数量（含最上面的 + 加号按钮）
    var visibleMarkButtonCount: Int {
        guard isExpanded, markDockExpanded else { return 0 }
        return 1 + min(markBadges.count, kEdgeDockMaxVisibleMarks)
    }

    private var hoveredTarget: HitTarget?
    private var lastMouse = NSPoint.zero
    private var mouseStart = NSPoint.zero
    private var dragging = false
    private var cursorPushed = false
    private var symbolCache: [String: NSImage] = [:]

    override var isFlipped: Bool { true }

    override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }

    override func updateTrackingAreas() {
        super.updateTrackingAreas()
        for area in trackingAreas { removeTrackingArea(area) }
        addTrackingArea(NSTrackingArea(rect: bounds, options: [.mouseEnteredAndExited, .mouseMoved, .activeAlways, .inVisibleRect], owner: self, userInfo: nil))
    }

    override func resetCursorRects() {
        addCursorRect(mainDotRect(), cursor: .openHand)
        if isExpanded {
            for i in 0..<kEdgeDockActionCount {
                addCursorRect(actionRect(i), cursor: .pointingHand)
            }
            if markDockShown {
                addCursorRect(addMarkRect(), cursor: .pointingHand)
                let count = min(markBadges.count, kEdgeDockMaxVisibleMarks)
                for i in 0..<count {
                    addCursorRect(markRect(i), cursor: .pointingHand)
                }
            }
        }
    }

    private var markDockShown: Bool { isExpanded && markDockExpanded }

    private var mainColumnX: CGFloat {
        (markDockShown && markColumnOnLeft) ? kEdgeDockWidth : 0
    }

    private var markColumnX: CGFloat {
        (markDockShown && markColumnOnLeft) ? 0 : kEdgeDockWidth
    }

    private func mainDotRect() -> NSRect {
        NSRect(x: mainColumnX, y: 0, width: kEdgeDockWidth, height: kEdgeDockDotHeight)
    }

    private func actionRect(_ index: Int) -> NSRect {
        let x = mainColumnX + (kEdgeDockWidth - kEdgeDockActionButtonSize) / 2
        let y = kEdgeDockDotHeight + CGFloat(index) * kEdgeDockActionRowHeight + (kEdgeDockActionRowHeight - kEdgeDockActionButtonSize) / 2
        return NSRect(x: x, y: y, width: kEdgeDockActionButtonSize, height: kEdgeDockActionButtonSize)
    }

    func addMarkRect() -> NSRect {
        let x = markColumnX + (kEdgeDockWidth - kEdgeDockActionButtonSize) / 2
        let y = (kEdgeDockDotHeight - kEdgeDockActionButtonSize) / 2
        return NSRect(x: x, y: y, width: kEdgeDockActionButtonSize, height: kEdgeDockActionButtonSize)
    }

    private func markRect(_ index: Int) -> NSRect {
        let x = markColumnX + (kEdgeDockWidth - kEdgeDockActionButtonSize) / 2
        let y = kEdgeDockDotHeight + CGFloat(index + 1) * kEdgeDockActionRowHeight + (kEdgeDockActionRowHeight - kEdgeDockActionButtonSize) / 2
        return NSRect(x: x, y: y, width: kEdgeDockActionButtonSize, height: kEdgeDockActionButtonSize)
    }

    private func hitTarget(at point: NSPoint) -> HitTarget? {
        if mainDotRect().contains(point) { return .main }
        guard isExpanded else { return nil }
        for i in 0..<kEdgeDockActionCount where actionRect(i).contains(point) {
            return .action(i + 1)
        }
        guard markDockShown else { return nil }
        if addMarkRect().contains(point) { return .addMark }
        let count = min(markBadges.count, kEdgeDockMaxVisibleMarks)
        for i in 0..<count where markRect(i).contains(point) {
            return .mark(i)
        }
        return nil
    }

    private func updateHover(at point: NSPoint?) {
        let target = point.flatMap { hitTarget(at: $0) }
        guard target != hoveredTarget else { return }
        hoveredTarget = target
        needsDisplay = true
        refreshTooltip()
    }

    func refreshTooltip() {
        guard let target = hoveredTarget else {
            toolTip = mainTooltip
            return
        }
        switch target {
        case .main:
            toolTip = mainTooltip
        case .action(let idx):
            let actionIndex = idx - 1
            if actionIndex >= 0 && actionIndex < actionTooltips.count {
                toolTip = actionTooltips[actionIndex]
            } else {
                toolTip = mainTooltip
            }
        case .addMark:
            toolTip = markAddTooltip.isEmpty ? mainTooltip : markAddTooltip
        case .mark(let idx):
            if idx >= 0 && idx < markTooltips.count {
                toolTip = markTooltips[idx]
            } else {
                toolTip = mainTooltip
            }
        }
    }

    override func mouseEntered(with event: NSEvent) {
        updateHover(at: convert(event.locationInWindow, from: nil))
    }

    override func mouseExited(with event: NSEvent) {
        updateHover(at: nil)
    }

    override func mouseMoved(with event: NSEvent) {
        if !dragging { updateHover(at: convert(event.locationInWindow, from: nil)) }
    }

    override func mouseDown(with event: NSEvent) {
        mouseStart = NSEvent.mouseLocation
        lastMouse = mouseStart
        dragging = false
        let point = convert(event.locationInWindow, from: nil)
        hoveredTarget = hitTarget(at: point)
        refreshTooltip()
        needsDisplay = true
    }

    override func mouseDragged(with event: NSEvent) {
        let p = NSEvent.mouseLocation
        if !dragging {
            let dx = p.x - mouseStart.x
            let dy = p.y - mouseStart.y
            if sqrt(dx * dx + dy * dy) > kEdgeDockDragThreshold {
                dragging = true
                hoveredTarget = nil
                refreshTooltip()
                NSCursor.closedHand.push()
                cursorPushed = true
                needsDisplay = true
            }
        }
        guard dragging else {
            lastMouse = p
            return
        }
        let delta = CGSize(width: p.x - lastMouse.x, height: p.y - lastMouse.y)
        lastMouse = p
        if delta.width != 0 || delta.height != 0 {
            onDrag?(delta)
        }
    }

    override func mouseUp(with event: NSEvent) {
        let wasDragging = dragging
        dragging = false
        if cursorPushed {
            NSCursor.pop()
            cursorPushed = false
        }
        if wasDragging {
            onDragEnd?()
        } else {
            let point = convert(event.locationInWindow, from: nil)
            if let target = hitTarget(at: point) {
                switch target {
                case .main:
                    onMainDotClick?()
                case .action(let idx):
                    onAction?(idx)
                case .addMark:
                    onAddMark?()
                case .mark(let index):
                    onMarkClick?(index)
                }
            }
        }
        updateHover(at: convert(event.locationInWindow, from: nil))
        needsDisplay = true
    }

    override func rightMouseDown(with event: NSEvent) {
        let point = convert(event.locationInWindow, from: nil)
        guard let target = hitTarget(at: point), case .mark(let index) = target else { return }
        let windowRect = convert(markRect(index), to: nil)
        let screenPoint = window?.convertToScreen(windowRect).origin ?? NSEvent.mouseLocation
        onMarkRightClick?(index, screenPoint)
    }

    override func draw(_ dirtyRect: NSRect) {
        NSColor.clear.setFill()
        bounds.fill()
        drawMainDot()
        guard isExpanded else { return }
        for i in 0..<kEdgeDockActionCount {
            drawActionButton(i)
        }
        guard markDockShown else { return }
        drawAddMarkButton()
        let count = min(markBadges.count, kEdgeDockMaxVisibleMarks)
        for i in 0..<count {
            drawMarkButton(i)
        }
    }

    private func drawMainDot() {
        let d: CGFloat = 9
        let rect = mainDotRect()
        let dotRect = NSRect(x: rect.midX - d / 2, y: rect.midY - d / 2, width: d, height: d)
        let hovered = hoveredTarget == .main || dragging
        let alpha: CGFloat = hovered ? 0.92 : 0.30
        let path = NSBezierPath(ovalIn: dotRect)
        if interactiveActive {
            NSColor(calibratedRed: 0.22, green: 0.82, blue: 0.62, alpha: alpha).setFill()
        } else {
            NSColor(calibratedWhite: 0.55, alpha: alpha).setFill()
        }
        path.fill()
        NSColor(calibratedWhite: 1.0, alpha: min(1.0, alpha * 0.88)).setStroke()
        path.lineWidth = 0.8
        path.stroke()
    }

    private func drawActionButton(_ index: Int) {
        let rect = actionRect(index)
        let actionIndex = index + 1
        let hovered = hoveredTarget == .action(actionIndex)
        let isToggle = actionIndex == 1
        let isMarkToggle = actionIndex == kEdgeDockActionCount
        let isMute = actionIndex == 3
        let isMimic = actionIndex == 5
        let circle = NSBezierPath(ovalIn: rect)

        var fillColor: NSColor
        var iconColor: NSColor
        var highlightStroke: NSColor?
        if isToggle && interactiveActive {
            fillColor = NSColor(calibratedRed: 0.16, green: 0.74, blue: 0.54, alpha: hovered ? 0.98 : 0.90)
            iconColor = NSColor(calibratedWhite: 1.0, alpha: 0.98)
        } else if isMimic && mimicActive {
            // 拟态激活：用所提取的拟态色柔和着色，并加一圈高亮描边
            fillColor = mimicColor.withAlphaComponent(hovered ? 0.98 : 0.88)
            let lum = 0.2126 * mimicColor.redComponent + 0.7152 * mimicColor.greenComponent + 0.0722 * mimicColor.blueComponent
            iconColor = lum > 0.55
                ? NSColor(calibratedWhite: 0.08, alpha: 0.96)
                : NSColor(calibratedWhite: 1.0, alpha: 0.98)
            highlightStroke = NSColor(calibratedWhite: 1.0, alpha: hovered ? 0.92 : 0.70)
        } else if isMarkToggle && markDockExpanded {
            fillColor = NSColor(calibratedRed: 0.90, green: 0.64, blue: 0.16, alpha: hovered ? 0.98 : 0.92)
            iconColor = NSColor(calibratedWhite: 1.0, alpha: 0.98)
        } else if isMute && !muted {
            fillColor = NSColor(calibratedRed: 0.22, green: 0.56, blue: 0.92, alpha: hovered ? 0.94 : 0.82)
            iconColor = NSColor(calibratedWhite: 1.0, alpha: 0.98)
        } else if isToggle && !interactiveActive {
            fillColor = NSColor(calibratedWhite: 0.10, alpha: hovered ? 0.82 : 0.46)
            iconColor = NSColor(calibratedWhite: 0.96, alpha: hovered ? 0.95 : 0.75)
        } else {
            fillColor = NSColor(calibratedWhite: 0.10, alpha: hovered ? 0.88 : 0.62)
            iconColor = NSColor(calibratedWhite: 0.96, alpha: hovered ? 0.98 : 0.88)
        }
        fillColor.setFill()
        circle.fill()
        if let highlightStroke = highlightStroke {
            highlightStroke.setStroke()
            circle.lineWidth = hovered ? 1.3 : 1.1
        } else {
            NSColor(calibratedWhite: 1.0, alpha: hovered ? 0.62 : 0.26).setStroke()
            circle.lineWidth = 0.7
        }
        circle.stroke()

        let symbolName: String
        if index < actionSymbols.count, !actionSymbols[index].isEmpty {
            symbolName = actionSymbols[index]
        } else {
            symbolName = "circle.fill"
        }
        drawSymbol(named: symbolName, in: rect, color: iconColor, pointSize: 10.0, maxIcon: 11.0)
    }

    private func drawSymbol(named name: String, in rect: NSRect, color: NSColor, pointSize: CGFloat, maxIcon: CGFloat) {
        guard let image = tintedSymbol(named: name, color: color, pointSize: pointSize) else { return }
        let scale = min(1.0, maxIcon / max(1.0, max(image.size.width, image.size.height)))
        let iconSize = NSSize(width: image.size.width * scale, height: image.size.height * scale)
        let iconRect = NSRect(x: rect.midX - iconSize.width / 2, y: rect.midY - iconSize.height / 2, width: iconSize.width, height: iconSize.height)
        image.draw(in: iconRect, from: .zero, operation: .sourceOver, fraction: 1.0, respectFlipped: true, hints: nil)
    }

    private func drawAddMarkButton() {
        let rect = addMarkRect()
        let hovered = hoveredTarget == .addMark
        let circle = NSBezierPath(ovalIn: rect)
        NSColor(calibratedWhite: 0.10, alpha: hovered ? 0.90 : 0.66).setFill()
        circle.fill()
        NSColor(calibratedWhite: 1.0, alpha: hovered ? 0.72 : 0.30).setStroke()
        circle.lineWidth = 0.7
        circle.stroke()
        let iconColor = NSColor(calibratedWhite: 1.0, alpha: hovered ? 0.98 : 0.90)
        drawSymbol(named: "plus", in: rect, color: iconColor, pointSize: 10.5, maxIcon: 11.0)
    }

    private func drawMarkButton(_ index: Int) {
        let rect = markRect(index)
        let hovered = hoveredTarget == .mark(index)
        let isActive = activeMarkIndex == index
        let circle = NSBezierPath(ovalIn: rect)
        if isActive {
            NSColor(calibratedRed: 0.22, green: 0.56, blue: 0.92, alpha: hovered ? 0.98 : 0.90).setFill()
        } else {
            NSColor(calibratedWhite: 0.10, alpha: hovered ? 0.92 : 0.68).setFill()
        }
        circle.fill()
        if isActive {
            NSColor(calibratedRed: 0.62, green: 0.86, blue: 1.0, alpha: 0.96).setStroke()
            circle.lineWidth = 1.4
        } else {
            NSColor(calibratedWhite: 1.0, alpha: hovered ? 0.72 : 0.30).setStroke()
            circle.lineWidth = 0.7
        }
        circle.stroke()

        let badge = index < markBadges.count ? markBadges[index] : "★"
        let font = NSFont.systemFont(ofSize: badge.count > 1 ? 8.0 : 11.0, weight: .bold)
        let paragraph = NSMutableParagraphStyle()
        paragraph.alignment = .center
        let attrs: [NSAttributedString.Key: Any] = [
            .font: font,
            .foregroundColor: NSColor(calibratedWhite: 1.0, alpha: 0.98),
            .paragraphStyle: paragraph
        ]
        let text = NSAttributedString(string: badge, attributes: attrs)
        let size = text.size()
        let textRect = NSRect(x: rect.midX - size.width / 2, y: rect.midY - size.height / 2 - 0.5, width: size.width, height: size.height)
        text.draw(in: textRect)
    }

    private func tintedSymbol(named name: String, color: NSColor, pointSize: CGFloat) -> NSImage? {
        let key = "\(name)|\(pointSize)|\(color.description)"
        if let cached = symbolCache[key] { return cached }
        guard let base = NSImage(systemSymbolName: name, accessibilityDescription: nil) else { return nil }
        let config = NSImage.SymbolConfiguration(pointSize: pointSize, weight: .semibold)
            .applying(NSImage.SymbolConfiguration(paletteColors: [color]))
        guard let image = base.withSymbolConfiguration(config) else { return nil }
        symbolCache[key] = image
        return image
    }
}

final class PlayerWebView: WKWebView {
    override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }
}

final class VideoLayerView: NSView {
    let playerLayer = AVPlayerLayer()
    let ghostLayer = CALayer()
    var onClick: (() -> Void)?

    override init(frame frameRect: NSRect) {
        super.init(frame: frameRect)
        wantsLayer = true
        layer?.backgroundColor = NSColor.clear.cgColor
        playerLayer.videoGravity = .resizeAspect
        playerLayer.backgroundColor = NSColor.clear.cgColor
        ghostLayer.backgroundColor = NSColor.clear.cgColor
        ghostLayer.contentsGravity = .resizeAspect
        ghostLayer.isHidden = true
        layer?.addSublayer(playerLayer)
        layer?.addSublayer(ghostLayer)
    }

    required init?(coder: NSCoder) { fatalError() }

    override func layout() {
        super.layout()
        playerLayer.frame = bounds
        ghostLayer.frame = bounds
    }

    override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }

    override func mouseDown(with event: NSEvent) {
        onClick?()
    }
}

// MARK: - 热键回调（C 函数指针，不能捕获上下文）

private func carbonHotKeyHandler(_ callRef: EventHandlerCallRef?, _ event: EventRef?, _ userData: UnsafeMutableRawPointer?) -> OSStatus {
    guard let event = event else { return noErr }
    var hotKeyID = EventHotKeyID()
    let status = GetEventParameter(event, EventParamName(kEventParamDirectObject), EventParamType(typeEventHotKeyID), nil, MemoryLayout<EventHotKeyID>.size, nil, &hotKeyID)
    if status == noErr {
        let id = hotKeyID.id
        DispatchQueue.main.async {
            if let delegate = NSApp.delegate as? AppDelegate {
                delegate.handleHotKey(id)
            }
        }
    }
    return noErr
}

// MARK: - AppDelegate

final class AppDelegate: NSObject, NSApplicationDelegate, NSWindowDelegate, NSMenuDelegate, WKNavigationDelegate, WKUIDelegate, WKScriptMessageHandler {

    enum Source {
        case web(URL)
        case video(URL)
        case novel(URL)
    }

    let defaults = UserDefaults.standard

    var window: OverlayWindow!
    var container: NSView!
    var webView: PlayerWebView!
    var videoView: VideoLayerView?
    var dragStrip: DragStripView!
    var edgeDockPanel: EdgeDockPanel?
    var edgeDockView: EdgeDockView?
    var edgeDockSide = "right" // "right" / "left"
    var edgeDockExpanded = false
    var markDockExpanded = false
    var savedMarks: [SavedMark] = []
    var player: AVPlayer?

    var statusItem: NSStatusItem?
    var statusMenu: NSMenu?
    var visibilityItem: NSMenuItem?
    var interactiveModeItem: NSMenuItem?
    var loginModeItem: NSMenuItem?
    var edgeDockSideItem: NSMenuItem?
    var mimicMenuItem: NSMenuItem?
    var mimicLineModeItem: NSMenuItem?
    var cardMimicMenuItem: NSMenuItem?
    var marksRootItem: NSMenuItem?
    var addMarkMenuItem: NSMenuItem?
    var marksMenuItems: [NSMenuItem] = []
    var clearAllMarksItem: NSMenuItem?
    var clearCookiesItem: NSMenuItem?
    var muteItem: NSMenuItem?
    var displayModeItems: [NSMenuItem] = []
    var sceneModeItems: [NSMenuItem] = []
    var newsRefreshItems: [NSMenuItem] = []
    var hideFromScreenShareItem: NSMenuItem?
    var opacityMenuItems: [NSMenuItem] = []
    var flashWorkItem: DispatchWorkItem?

    // 窗口内悬浮胶囊 HUD（解决菜单栏图标被收进 << 时 flash 看不见的问题）
    var hudPanel: HudPanel?
    var hudLabel: NSTextField?
    var hudWorkItem: DispatchWorkItem?
    var hudGeneration = 0

    var hotKeys: [EventHotKeyRef?] = []
    var hotKeyHandlerRef: EventHandlerRef?
    var hotKeyStatus: [(name: String, status: OSStatus)] = []
    var hotKeyHandlerStatus: OSStatus = noErr

    var opacity: CGFloat = kDefaultOpacity
    var clickThrough = true
    var muted = kDefaultMuted
    var displayMode = kDefaultDisplayMode // 0 原色 1 线稿 2 灰度隐身
    var hideFromScreenShare = true
    var smartFocus = true
    var autoFitAspect = true
    var lineMode = 0 // 0 自动（跟随外观） 1 深色线条 2 浅色线条 3 拟态（吸管采色）
    var lineModeItems: [NSMenuItem] = []
    // 零权限一次采集拟态配色（NSColorSampler 提取的背景色 -> 伪装线稿 RGB）
    var mimicLineR: Double = 0.16
    var mimicLineG: Double = 0.18
    var mimicLineB: Double = 0.22
    var mimicBgHex: String = ""
    var mimicHasSample: Bool = false
    // v0.5.1 空间拟态场（160×100 PNG data URL + 解码后的 CGImage）
    var mimicCardFieldB64: String = ""
    var mimicFieldCGImage: CGImage?
    var selftestCardFieldURL: String = ""
    var languageMode = 0 // 0 自动跟随系统 1 中文 2 English
    var languageItems: [NSMenuItem] = []
    var smartFocusItem: NSMenuItem?
    var autoFitAspectItem: NSMenuItem?
    var loginModeActive = false
    var loginSavedDisplayMode = kDefaultDisplayMode
    var loginSavedClickThrough = true
    var loginSavedOpacity: CGFloat = kDefaultOpacity
    var showingNotice = true
    var videoOutput: AVPlayerItemVideoOutput?
    var videoPreferredTransform: CGAffineTransform = .identity
    var ghostTimer: Timer?
    var _ghostContext: CIContext?
    var ghostContext: CIContext {
        if let c = _ghostContext { return c }
        let c: CIContext
        if MTLCreateSystemDefaultDevice() != nil {
            c = CIContext(options: [.useSoftwareRenderer: false])
        } else {
            c = CIContext(options: [.useSoftwareRenderer: true])
        }
        _ghostContext = c
        return c
    }
    var currentSource: Source?
    var ghostFrames: [WKFrameInfo] = []

    // 场景模式与新闻定时刷新
    var sceneMode: SceneMode = .shortVideo
    var newsRefreshInterval = 0
    var newsAutoRefreshTimer: Timer?

    // 本地 txt 小说阅读器状态
    var novelLogStyle = false
    var novelProgressMap: [String: Double] = [:]
    var novelCurrentURL: URL?
    var novelText = ""
    var novelContentInjected = false

    // 自检期间不污染用户真实的场景记忆，用内存表模拟
    var selftestSceneFrames: [Int: NSRect] = [:]
    var selftestSceneOpacity: [Int: CGFloat] = [:]
    var selftestSceneDisplayMode: [Int: Int] = [:]

    var selftest = false
    var selftestSnapshotPath = "/tmp/lazyscout-selftest.png"
    var selftestReportPath = "/tmp/lazyscout-selftest.json"
    var selftestChecks: [[String: Any]] = []
    var selftestSnapshotStarted = false
    var selftestFallbackWork: DispatchWorkItem?

    // MARK: 启动

    func applicationDidFinishLaunching(_ notification: Notification) {
        let env = ProcessInfo.processInfo.environment
        selftest = env["STEALTH_SELFTEST"] == "1" || CommandLine.arguments.contains("--selftest")
        if let p = env["STEALTH_SELFTEST_SNAPSHOT"], !p.isEmpty { selftestSnapshotPath = p }
        if let p = env["STEALTH_SELFTEST_REPORT"], !p.isEmpty { selftestReportPath = p }

        if selftest {
            opacity = kDefaultOpacity
            clickThrough = true
            muted = kDefaultMuted
            displayMode = kDefaultDisplayMode
            hideFromScreenShare = true
            smartFocus = true
            autoFitAspect = true
            lineMode = 0
            mimicLineR = 0.16
            mimicLineG = 0.18
            mimicLineB = 0.22
            mimicBgHex = ""
            mimicHasSample = false
            mimicCardFieldB64 = ""
            mimicFieldCGImage = nil
            selftestCardFieldURL = ""
            languageMode = 0
            loginModeActive = false
            loginSavedDisplayMode = kDefaultDisplayMode
            loginSavedClickThrough = true
            loginSavedOpacity = kDefaultOpacity
            sceneMode = .shortVideo
            newsRefreshInterval = 0
            novelLogStyle = false
            novelProgressMap = [:]
            selftestSceneFrames = [:]
            selftestSceneOpacity = [:]
            selftestSceneDisplayMode = [:]
            edgeDockSide = "right"
            edgeDockExpanded = false
            markDockExpanded = false
            savedMarks = []
        } else {
            // 三档显示模式兼容迁移：没有 displayMode key 时按旧的 ghost bool 迁移
            let hadDisplayMode = defaults.object(forKey: "displayMode") != nil
            let hadGhost = defaults.object(forKey: "ghost") != nil
            let legacyGhost = hadGhost ? defaults.bool(forKey: "ghost") : kDefaultGhost
            let migratedDisplayMode = hadDisplayMode ? max(0, min(2, defaults.integer(forKey: "displayMode"))) : (legacyGhost ? 1 : 0)
            let hadLoginSavedDisplayMode = defaults.object(forKey: "loginSavedDisplayMode") != nil
            let hadLoginSavedGhost = defaults.object(forKey: "loginSavedGhost") != nil
            let migratedLoginSavedDisplayMode = hadLoginSavedDisplayMode
                ? max(0, min(2, defaults.integer(forKey: "loginSavedDisplayMode")))
                : (hadLoginSavedGhost ? (defaults.bool(forKey: "loginSavedGhost") ? 1 : 0) : kDefaultDisplayMode)
            defaults.register(defaults: [
                "opacity": Double(kDefaultOpacity),
                "clickThrough": true,
                "muted": kDefaultMuted,
                "ghost": migratedDisplayMode != 0,
                "displayMode": migratedDisplayMode,
                "hideFromScreenShare": true,
                "smartFocus": true,
                "autoFitAspect": true,
                "lineMode": 0,
                "mimicLineR": 0.16,
                "mimicLineG": 0.18,
                "mimicLineB": 0.22,
                "mimicBgHex": "",
                "mimicHasSample": false,
                "mimicCardFieldB64": "",
                "suppressMimicCaptureNotice": false,
                "languageMode": 0,
                "loginModeActive": false,
                "loginSavedGhost": migratedLoginSavedDisplayMode != 0,
                "loginSavedDisplayMode": migratedLoginSavedDisplayMode,
                "loginSavedClickThrough": true,
                "loginSavedOpacity": Double(kDefaultOpacity),
                "sceneMode": 1,
                "newsRefreshInterval": 0,
                "novelLogStyle": false,
                "edgeDockSide": "right"
            ])
            let stored = CGFloat(defaults.double(forKey: "opacity"))
            let legacyOpacity = (stored >= 0.05 && stored <= 1.0) ? stored : kDefaultOpacity
            clickThrough = defaults.bool(forKey: "clickThrough")
            muted = defaults.bool(forKey: "muted")
            hideFromScreenShare = defaults.bool(forKey: "hideFromScreenShare")
            smartFocus = defaults.bool(forKey: "smartFocus")
            autoFitAspect = defaults.bool(forKey: "autoFitAspect")
            lineMode = max(0, min(3, defaults.integer(forKey: "lineMode")))
            mimicLineR = defaults.double(forKey: "mimicLineR")
            mimicLineG = defaults.double(forKey: "mimicLineG")
            mimicLineB = defaults.double(forKey: "mimicLineB")
            mimicBgHex = defaults.string(forKey: "mimicBgHex") ?? ""
            mimicHasSample = defaults.bool(forKey: "mimicHasSample")
            mimicCardFieldB64 = defaults.string(forKey: "mimicCardFieldB64") ?? ""
            if !mimicCardFieldB64.isEmpty {
                mimicFieldCGImage = decodeMimicFieldImage(from: mimicCardFieldB64)
                if mimicFieldCGImage == nil {
                    mimicCardFieldB64 = ""
                }
            }
            languageMode = max(0, min(2, defaults.integer(forKey: "languageMode")))
            loginModeActive = defaults.bool(forKey: "loginModeActive")
            loginSavedDisplayMode = max(0, min(2, defaults.integer(forKey: "loginSavedDisplayMode")))
            loginSavedClickThrough = defaults.bool(forKey: "loginSavedClickThrough")
            let storedSaved = CGFloat(defaults.double(forKey: "loginSavedOpacity"))
            loginSavedOpacity = (storedSaved >= 0.05 && storedSaved <= 1.0) ? storedSaved : kDefaultOpacity

            // 场景模式与各场景独立参数记忆
            let storedSceneRaw = defaults.integer(forKey: "sceneMode")
            sceneMode = SceneMode(rawValue: storedSceneRaw) ?? .shortVideo
            let sceneOpacityKey = "sceneOpacity_\(sceneMode.rawValue)"
            if defaults.object(forKey: sceneOpacityKey) != nil {
                let sceneStored = CGFloat(defaults.double(forKey: sceneOpacityKey))
                opacity = (sceneStored >= 0.05 && sceneStored <= 1.0) ? sceneStored : sceneMode.defaultOpacity
            } else if sceneMode == .shortVideo, defaults.object(forKey: "opacity") != nil {
                opacity = legacyOpacity
            } else {
                opacity = sceneMode.defaultOpacity
            }
            let sceneDisplayKey = "sceneDisplayMode_\(sceneMode.rawValue)"
            if defaults.object(forKey: sceneDisplayKey) != nil {
                displayMode = max(0, min(2, defaults.integer(forKey: sceneDisplayKey)))
            } else if sceneMode == .shortVideo, hadDisplayMode {
                displayMode = migratedDisplayMode
            } else if sceneMode == .shortVideo, hadGhost {
                displayMode = legacyGhost ? 1 : 0
            } else {
                displayMode = sceneMode.defaultDisplayMode
            }

            let allowedNews = [0, 60, 180, 300]
            let storedNews = defaults.integer(forKey: "newsRefreshInterval")
            newsRefreshInterval = allowedNews.contains(storedNews) ? storedNews : 0
            novelLogStyle = defaults.bool(forKey: "novelLogStyle")
            novelProgressMap = [:]
            if let map = defaults.dictionary(forKey: "novelProgressMap") {
                for (key, value) in map {
                    if let number = value as? NSNumber {
                        novelProgressMap[key] = number.doubleValue
                    } else if let doubleValue = value as? Double {
                        novelProgressMap[key] = doubleValue
                    }
                }
            }
            if loginModeActive {
                // 上次退出时停在操作态：启动后仍保持原色 + 可点击 + 不透明，⌥T 才能真正切回摸鱼
                displayMode = 0
                clickThrough = false
                opacity = 1.0
            }
            let storedEdgeDockSide = defaults.string(forKey: "edgeDockSide") ?? "right"
            edgeDockSide = storedEdgeDockSide == "left" ? "left" : "right"
            edgeDockExpanded = false
            markDockExpanded = false
            loadSavedMarks()
        }

        // 线稿颜色「自动（跟随外观）」：监听系统深浅色切换，实时重套魔术布
        DistributedNotificationCenter.default().addObserver(
            self,
            selector: #selector(interfaceThemeChanged(_:)),
            name: NSNotification.Name("AppleInterfaceThemeChangedNotification"),
            object: nil
        )
        NotificationCenter.default.addObserver(
            self,
            selector: #selector(screenParametersChanged(_:)),
            name: NSApplication.didChangeScreenParametersNotification,
            object: nil
        )

        setupMainMenu()
        setupWindow()
        if !selftest { setupStatusItem() }
        applyClickThrough()
        applyScreenShareProtection()
        updateStatusIcon()
        updateMenuStates()

        registerHotKeys()
        applyMuted()

        if selftest {
            runSelfTest()
        } else {
            restoreFrame()
            restoreStateAndLoad()
            applyAlpha()
            window.orderFrontRegardless()
            positionEdgeDock()
            syncEdgeDockVisibility()
            applyGhost()
            refreshNewsAutoRefreshTimer()
            applyMuted()
        }
    }

    @objc func interfaceThemeChanged(_ notification: Notification) {
        DispatchQueue.main.async { [weak self] in
            guard let self = self, self.lineMode == 0 else { return }
            self.applyGhost()
        }
    }

    @objc func screenParametersChanged(_ notification: Notification) {
        DispatchQueue.main.async { [weak self] in
            self?.positionEdgeDock()
        }
    }

    func applicationWillTerminate(_ notification: Notification) {
        if !selftest {
            flushSaveFrame()
            saveFrame()
            saveState()
        }
    }

    func applicationShouldTerminateAfterLastWindowClosed(_ sender: NSApplication) -> Bool { false }

    // 窗口被隐藏后，再次双击 App（Finder 的 reopen 事件）把窗口叫回来。
    // 状态栏图标在菜单栏放不下时会被系统收进「<<」溢出区，这条是兜底入口。
    func applicationShouldHandleReopen(_ sender: NSApplication, hasVisibleWindows flag: Bool) -> Bool {
        if !window.isVisible { showWindow() }
        return true
    }

    // MARK: 主菜单（给弹窗输入框的 ⌘C/⌘V 用）

    func setupMainMenu() {
        let main = NSMenu()
        let appItem = NSMenuItem()
        main.addItem(appItem)
        let appMenu = NSMenu(title: L("摸鱼播放器", "LazyScout"))
        appMenu.addItem(withTitle: L("退出摸鱼播放器", "Quit LazyScout"), action: #selector(NSApplication.terminate(_:)), keyEquivalent: "q")
        appItem.submenu = appMenu

        let editItem = NSMenuItem()
        main.addItem(editItem)
        let edit = NSMenu(title: L("编辑", "Edit"))
        edit.addItem(withTitle: L("撤销", "Undo"), action: NSSelectorFromString("undo:"), keyEquivalent: "z")
        edit.addItem(withTitle: L("重做", "Redo"), action: NSSelectorFromString("redo:"), keyEquivalent: "Z")
        edit.addItem(.separator())
        edit.addItem(withTitle: L("剪切", "Cut"), action: NSSelectorFromString("cut:"), keyEquivalent: "x")
        edit.addItem(withTitle: L("复制", "Copy"), action: NSSelectorFromString("copy:"), keyEquivalent: "c")
        edit.addItem(withTitle: L("粘贴", "Paste"), action: NSSelectorFromString("paste:"), keyEquivalent: "v")
        edit.addItem(withTitle: L("全选", "Select All"), action: NSSelectorFromString("selectAll:"), keyEquivalent: "a")
        editItem.submenu = edit
        NSApp.mainMenu = main
    }

    // MARK: 语言（自动跟随系统 / 中文 / English）

    func isEnglishUI() -> Bool {
        if languageMode == 1 { return false }
        if languageMode == 2 { return true }
        let preferred = Locale.preferredLanguages.first?.lowercased() ?? "zh"
        return !preferred.hasPrefix("zh")
    }

    func L(_ zh: String, _ en: String) -> String {
        isEnglishUI() ? en : zh
    }

    func sceneTitle(_ mode: SceneMode) -> String {
        switch mode {
        case .shortVideo: return L("短视频", "Short Video")
        case .video: return L("视频", "Video")
        case .novel: return L("小说", "Novel")
        case .news: return L("新闻", "News")
        }
    }

    func applyWebLanguage() {
        let lang = isEnglishUI() ? "en" : "zh"
        webView?.evaluateJavaScript("window.__stealthSetLang && window.__stealthSetLang('\(lang)')", completionHandler: nil)
    }

    func setLanguageMode(_ mode: Int) {
        languageMode = max(0, min(2, mode))
        if !selftest { defaults.set(languageMode, forKey: "languageMode") }
        saveState()
        setupMainMenu()
        rebuildStatusMenu()
        window?.title = L("摸鱼播放器", "LazyScout")
        updateStatusIcon()
        updateMenuStates()
        applyWebLanguage()
        flash(L("界面语言：中文", "Language: English"))
    }

    // MARK: 窗口

    func defaultFrame(for mode: SceneMode) -> NSRect {
        let mouse = NSEvent.mouseLocation
        let screen = NSScreen.screens.first(where: { NSMouseInRect(mouse, $0.frame, false) }) ?? NSScreen.main ?? NSScreen.screens.first
        let visible = screen?.visibleFrame ?? NSRect(x: 0, y: 0, width: 1280, height: 800)
        let size = mode.defaultSize
        let width = min(size.width, max(220, visible.width - 48))
        let height = min(size.height, max(220, visible.height - 60))
        return NSRect(x: visible.maxX - width - 24, y: visible.minY + 30, width: width, height: height)
    }

    func defaultFrame() -> NSRect {
        defaultFrame(for: sceneMode)
    }

    func setupWindow() {
        let frame = defaultFrame()
        let w = OverlayWindow(contentRect: frame, styleMask: [.titled, .closable, .miniaturizable, .resizable, .fullSizeContentView], backing: .buffered, defer: false)
        w.title = L("摸鱼播放器", "LazyScout")
        w.titleVisibility = .hidden
        w.titlebarAppearsTransparent = true
        w.isMovableByWindowBackground = false
        w.isOpaque = false
        w.backgroundColor = .clear
        w.hasShadow = false
        w.level = .floating
        w.collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary, .ignoresCycle]
        w.hidesOnDeactivate = false
        w.isReleasedWhenClosed = false
        w.delegate = self
        for button in [NSWindow.ButtonType.closeButton, .miniaturizeButton, .zoomButton] {
            w.standardWindowButton(button)?.isHidden = true
        }

        let content = NSView(frame: NSRect(origin: .zero, size: frame.size))
        content.wantsLayer = true
        content.layer?.backgroundColor = NSColor.clear.cgColor
        content.layer?.cornerRadius = 14
        content.layer?.masksToBounds = true
        content.autoresizesSubviews = true
        w.contentView = content
        container = content

        let config = WKWebViewConfiguration()
        config.websiteDataStore = selftest ? .nonPersistent() : .default()
        config.mediaTypesRequiringUserActionForPlayback = []
        config.defaultWebpagePreferences.allowsContentJavaScript = true
        config.preferences.javaScriptCanOpenWindowsAutomatically = true
        // 声音双向强同步：文档开始注入，递归扫描 document + open Shadow DOM，
        // 捕获阶段监听 play / playing / loadedmetadata / volumechange，静音态持续锁死、 有声态自动保活。
        let muteScript = WKUserScript(source: #"""
        (function () {
          if (typeof window.__stealthMuted === 'undefined') {
            window.__stealthMuted = true;
          }
          var applying = 0;

          function isMedia(el) {
            try {
              if (!el || !el.tagName) return false;
              var tag = String(el.tagName).toUpperCase();
              return tag === 'VIDEO' || tag === 'AUDIO';
            } catch (e) { return false; }
          }

          function bindRoot(root) {
            if (!root || root.__stealthMuteRootBound) return;
            root.__stealthMuteRootBound = true;
            try {
              root.addEventListener('play', onMuteEvent, true);
              root.addEventListener('playing', onMuteEvent, true);
              root.addEventListener('loadedmetadata', onMuteEvent, true);
              root.addEventListener('volumechange', onMuteEvent, true);
            } catch (e) {}
            try {
              if (muteObserver && root !== document && root.nodeType === 11) {
                muteObserver.observe(root, { childList: true, subtree: true });
              }
            } catch (e) {}
          }

          function collectMedia(root, out, depth) {
            out = out || [];
            depth = depth || 0;
            if (!root || depth > 10) return out;
            bindRoot(root);
            try {
              var media = root.querySelectorAll ? root.querySelectorAll('video,audio') : [];
              for (var i = 0; i < media.length; i++) {
                var el = media[i];
                if (el && out.indexOf(el) === -1) {
                  out.push(el);
                  bindRoot(el);
                }
              }
              var all = root.querySelectorAll ? root.querySelectorAll('*') : [];
              for (var k = 0; k < all.length; k++) {
                var node = all[k];
                if (node && node.shadowRoot) {
                  collectMedia(node.shadowRoot, out, depth + 1);
                }
              }
            } catch (e) {}
            return out;
          }

          function enforceOnElement(el, mutedFlag) {
            if (!isMedia(el)) return;
            if (mutedFlag) {
              if (!el.muted) {
                try { el.muted = true; } catch (e) {}
              }
            } else {
              if (!(el.volume > 0)) {
                try { el.volume = 1.0; } catch (e) {}
              }
              if (el.muted) {
                try { el.muted = false; } catch (e) {}
              }
            }
          }

          function onMuteEvent(event) {
            try {
              if (!event || event.__stealthMuteHandled) return;
              event.__stealthMuteHandled = true;
              var el = event.target;
              if (!isMedia(el)) return;
              if (applying > 0) return;
              var mutedFlag = window.__stealthMuted !== false;
              if (event.type === 'volumechange') {
                if (mutedFlag) {
                  if (!el.muted) { try { el.muted = true; } catch (e) {} }
                } else if (el.muted) {
                  try { el.muted = false; } catch (e) {}
                  if (!(el.volume > 0)) { try { el.volume = 1.0; } catch (e) {} }
                }
                return;
              }
              window.__stealthApplyMute(mutedFlag);
            } catch (e) {}
          }

          window.__stealthCollectMedia = function (root) {
            return collectMedia(root || document, [], 0);
          };

          window.__stealthApplyMute = function (mutedFlag) {
            var flag = (mutedFlag === true || mutedFlag === 1 || mutedFlag === 'true' || mutedFlag === '1');
            window.__stealthMuted = flag;
            if (applying > 0) return flag;
            applying++;
            try {
              var list = collectMedia(document, [], 0);
              for (var i = 0; i < list.length; i++) {
                enforceOnElement(list[i], flag);
              }
            } finally {
              applying--;
            }
            return flag;
          };

          var muteObserver = null;
          var muteScanTimer = null;
          var pendingMuteNodes = [];
          function scanAddedNode(node, depth, mutedFlag) {
            if (!node || depth > 10) return;
            if (isMedia(node)) {
              bindRoot(node);
              enforceOnElement(node, mutedFlag);
            }
            try {
              if (node.shadowRoot) {
                bindRoot(node.shadowRoot);
                var shadowList = collectMedia(node.shadowRoot, [], depth + 1);
                for (var s = 0; s < shadowList.length; s++) enforceOnElement(shadowList[s], mutedFlag);
              }
            } catch (e) {}
            try {
              var children = node.children || [];
              for (var c = 0; c < children.length; c++) scanAddedNode(children[c], depth + 1, mutedFlag);
            } catch (e) {}
          }
          function queueMuteScan(nodes) {
            if (!nodes || !nodes.length) return;
            for (var i = 0; i < nodes.length; i++) {
              var n = nodes[i];
              if (n && pendingMuteNodes.indexOf(n) === -1) pendingMuteNodes.push(n);
            }
            if (muteScanTimer !== null) return;
            muteScanTimer = setTimeout(function () {
              muteScanTimer = null;
              var list = pendingMuteNodes;
              pendingMuteNodes = [];
              if (applying > 0) {
                queueMuteScan(list);
                return;
              }
              applying++;
              try {
                var flag = window.__stealthMuted !== false;
                for (var j = 0; j < list.length; j++) scanAddedNode(list[j], 0, flag);
              } finally {
                applying--;
              }
            }, 120);
          }
          function startMuteObserver() {
            if (muteObserver || typeof MutationObserver === 'undefined') return;
            try {
              muteObserver = new MutationObserver(function (records) {
                var added = [];
                for (var i = 0; i < records.length; i++) {
                  var r = records[i];
                  if (!r || r.type !== 'childList' || !r.addedNodes) continue;
                  for (var k = 0; k < r.addedNodes.length; k++) {
                    var node = r.addedNodes[k];
                    if (node && node.nodeType === 1) added.push(node);
                  }
                }
                if (added.length) queueMuteScan(added);
              });
              var root = document.documentElement || document;
              muteObserver.observe(root, { childList: true, subtree: true });
            } catch (e) { muteObserver = null; }
          }

          startMuteObserver();
          bindRoot(document);
          try {
            var initialMuted = window.__stealthMuted !== false;
            var initList = collectMedia(document, [], 0);
            for (var j = 0; j < initList.length; j++) {
              enforceOnElement(initList[j], initialMuted);
            }
          } catch (e) {}
        })();
        """#, injectionTime: .atDocumentStart, forMainFrameOnly: false)
        config.userContentController.addUserScript(muteScript)

        // 魔术布（线稿层）：给页面注入 SVG 边缘滤镜，把内容去色成只剩轮廓、背景透明。
        let ghostScript = WKUserScript(source: """
        (function () {
          var styleId = 'stealth-ghost-style';
          var svgId = 'stealth-ghost-svg';
          function ensureStyle() {
            if (document.getElementById(styleId)) return;
            var style = document.createElement('style');
            style.id = styleId;
            style.textContent =
              'html.stealth-ghost, html.stealth-ghost body { background: transparent !important; background-color: transparent !important; }' +
              'html.stealth-ghost * { background-color: transparent !important; background-image: none !important; box-shadow: none !important; text-shadow: none !important; }' +
              'html.stealth-ghost *, html.stealth-ghost *::before, html.stealth-ghost *::after { animation: none !important; transition: none !important; }' +
              'html.stealth-ghost body { filter: url(#stealth-ghost-filter) !important; -webkit-filter: url(#stealth-ghost-filter) !important; will-change: filter; }' +
              // 视频智能聚焦时：去掉 body 滤镜与 will-change，避免 CSS 规范把 body 变成 position:fixed 的包含块导致视频飞回页面顶部；同时隐藏 body 下一切非目标元素，只让线稿画布/目标视频铺满视口，与灰度隐身模式 100% 对齐
              'html.stealth-ghost.stealth-focus-video body { filter: none !important; -webkit-filter: none !important; will-change: auto !important; visibility: hidden !important; }' +
              'html.stealth-ghost.stealth-focus-video .stealth-ghost-video-canvas { visibility: visible !important; }' +
              'html.stealth-dim, html.stealth-dim body { background: transparent !important; background-color: transparent !important; }' +
              'html.stealth-dim { filter: grayscale(1) contrast(0.85) brightness(0.95) !important; -webkit-filter: grayscale(1) contrast(0.85) brightness(0.95) !important; }' +
              // 小说纯净模式：透明底、隐藏滚动条、隐藏广告/常见干扰块、去除底色阴影、柔和单色文字
              'html.stealth-novel, html.stealth-novel body { background: transparent !important; background-color: transparent !important; }' +
              'html.stealth-novel { scrollbar-width: none !important; -ms-overflow-style: none !important; }' +
              'html.stealth-novel::-webkit-scrollbar, html.stealth-novel body::-webkit-scrollbar, html.stealth-novel *::-webkit-scrollbar { display: none !important; width: 0 !important; height: 0 !important; }' +
              'html.stealth-novel aside, html.stealth-novel nav, html.stealth-novel footer, html.stealth-novel header, html.stealth-novel [class*="ad-"], html.stealth-novel [class*="banner"] { display: none !important; }' +
              'html.stealth-novel *, html.stealth-novel *::before, html.stealth-novel *::after { background-color: transparent !important; background-image: none !important; box-shadow: none !important; }' +
              'html.stealth-novel body, html.stealth-novel body * { color: var(--stealth-novel-ink, rgba(22,24,28,0.88)) !important; text-shadow: none !important; }' +
              // 内置本地小说阅读器（novel.html）保留自己的标题栏、进度条与皮肤配色
              'html.stealth-novel #dochead { display: flex !important; }' +
              'html.stealth-novel #progressline { background: var(--faint) !important; }' +
              'html.stealth-novel #progressfill { background: var(--soft) !important; }' +
              'html.stealth-novel #scroller, html.stealth-novel #scroller * { color: var(--ink) !important; }' +
              'html.stealth-novel #statusbar, html.stealth-novel #statusbar * { color: var(--soft) !important; }' +
              // 新闻隐身模式：透明/极淡底、隐藏滚动条、保留清晰文字，图片/视频压成灰度淡化
              'html.stealth-news, html.stealth-news body { background: transparent !important; background-color: transparent !important; }' +
              'html.stealth-news { scrollbar-width: none !important; -ms-overflow-style: none !important; }' +
              'html.stealth-news::-webkit-scrollbar, html.stealth-news body::-webkit-scrollbar, html.stealth-news *::-webkit-scrollbar { display: none !important; width: 0 !important; height: 0 !important; }' +
              'html.stealth-news body, html.stealth-news body * { color: var(--stealth-news-ink, rgba(22,24,28,0.92)) !important; text-shadow: none !important; }' +
              'html.stealth-news img, html.stealth-news picture, html.stealth-news video, html.stealth-news [role="img"] { filter: grayscale(1) opacity(0.35) contrast(0.85) !important; -webkit-filter: grayscale(1) opacity(0.35) contrast(0.85) !important; }' +
              // 线稿画布边缘羽化：四周 5px 渐隐遮罩，消融卷积在画布边界产生的 1px 细框线
              '.stealth-ghost-video-canvas { -webkit-mask-image: linear-gradient(to right, transparent 0px, black 5px, black calc(100% - 5px), transparent 100%), linear-gradient(to bottom, transparent 0px, black 5px, black calc(100% - 5px), transparent 100%) !important; -webkit-mask-composite: source-in !important; mask-image: linear-gradient(to right, transparent 0px, black 5px, black calc(100% - 5px), transparent 100%), linear-gradient(to bottom, transparent 0px, black 5px, black calc(100% - 5px), transparent 100%) !important; mask-composite: intersect !important; }';
            (document.head || document.documentElement).appendChild(style);
          }
          function ensureSvg(r, g, b, fieldUrl) {
            var cr = Number(r);
            if (!isFinite(cr)) cr = 0.07;
            var cg = (typeof g === 'number' && isFinite(g)) ? Number(g) : cr;
            var cb = (typeof b === 'number' && isFinite(b)) ? Number(b) : cr;
            if (!isFinite(cg)) cg = cr;
            if (!isFinite(cb)) cb = cr;
            var field = (typeof fieldUrl === 'string') ? fieldUrl : '';
            if (field && field.indexOf('data:image/') !== 0) field = '';
            var key = cr + ',' + cg + ',' + cb;
            var existing = document.getElementById(svgId);
            if (existing) {
              if (window.__stealthGhostRgb === key && (window.__stealthGhostFieldKey || '') === field) return;
              existing.remove();
            }
            window.__stealthGhostRgb = key;
            window.__stealthGhostFieldKey = field;
            var ns = 'http://www.w3.org/2000/svg';
            var svg = document.createElementNS(ns, 'svg');
            svg.setAttribute('id', svgId);
            svg.setAttribute('width', '0');
            svg.setAttribute('height', '0');
            svg.setAttribute('aria-hidden', 'true');
            svg.style.position = 'absolute';
            var defs = document.createElementNS(ns, 'defs');
            var filter = document.createElementNS(ns, 'filter');
            filter.setAttribute('id', 'stealth-ghost-filter');
            if (field) {
              // 空间拟态场：滤镜区域必须精确 0%..100%，<feImage> 才能与画面 1:1 对齐
              filter.setAttribute('x', '0%');
              filter.setAttribute('y', '0%');
              filter.setAttribute('width', '100%');
              filter.setAttribute('height', '100%');
            } else {
              filter.setAttribute('x', '-5%');
              filter.setAttribute('y', '-5%');
              filter.setAttribute('width', '110%');
              filter.setAttribute('height', '110%');
            }
            filter.setAttribute('color-interpolation-filters', 'sRGB');
            var csR = cr.toFixed(3);
            var csG = cg.toFixed(3);
            var csB = cb.toFixed(3);
            if (field) {
              var safeField = field.replace(/&/g, '&amp;').replace(/"/g, '&quot;').replace(/</g, '&lt;').replace(/>/g, '&gt;');
              filter.innerHTML =
                '<feColorMatrix type="matrix" values="0.2126 0.7152 0.0722 0 0  0.2126 0.7152 0.0722 0 0  0.2126 0.7152 0.0722 0 0  0 0 0 1 0" result="gray"/>' +
                '<feConvolveMatrix in="gray" order="3" kernelMatrix="-1 -1 -1 -1 8 -1 -1 -1 -1" divisor="1" bias="0" targetX="1" targetY="1" edgeMode="duplicate" preserveAlpha="true" result="edges"/>' +
                '<feColorMatrix in="edges" type="matrix" values="0 0 0 0 1  0 0 0 0 1  0 0 0 0 1  2.4 2.4 2.4 0 0" result="edgeMask"/>' +
                '<feImage href="' + safeField + '" x="0%" y="0%" width="100%" height="100%" preserveAspectRatio="none" result="mimicField"/>' +
                '<feComposite in="mimicField" in2="edgeMask" operator="in"/>';
            } else {
              filter.innerHTML =
                '<feColorMatrix type="matrix" values="0.2126 0.7152 0.0722 0 0  0.2126 0.7152 0.0722 0 0  0.2126 0.7152 0.0722 0 0  0 0 0 1 0" result="gray"/>' +
                '<feConvolveMatrix in="gray" order="3" kernelMatrix="-1 -1 -1 -1 8 -1 -1 -1 -1" divisor="1" bias="0" targetX="1" targetY="1" edgeMode="duplicate" preserveAlpha="true" result="edges"/>' +
                '<feColorMatrix in="edges" type="matrix" values="0 0 0 0 ' + csR + '  0 0 0 0 ' + csG + '  0 0 0 0 ' + csB + '  2.4 2.4 2.4 0 0"/>';
            }
            defs.appendChild(filter);
            svg.appendChild(defs);
            document.documentElement.appendChild(svg);
          }
          // 视频单独处理：画布挂在 html 下、body 滤镜之外，避免每一帧把整页 SVG 滤镜重算一遍。
          var ghostVideoOn = false;
          var ghostVideoTimer = null;
          var ghostDrawQueued = false;
          var ghostRafId = 0;
          var ghostLineColor = 0.07;
          var ghostVideoCache = [];
          var ghostShadowVideos = [];
          var ghostRefreshTick = 0;
          var ghostLastShallowCount = -1;
          var ghostDirty = false;
          var ghostObserver = null;
          var ghostPollInterval = 600;
          function ghostCollect(scopeDoc, out, depth) {
            // 只扫本帧文档（含 open shadow root）：跨进程 iframe 的脚本会自己注入、各自处理。
            if (depth > 8) return;
            try {
              var vs = scopeDoc.querySelectorAll('video');
              for (var i = 0; i < vs.length; i++) {
                if (out.indexOf(vs[i]) === -1) out.push(vs[i]);
              }
              if (depth >= 8) return;
              var all = scopeDoc.querySelectorAll('*');
              for (var k = 0; k < all.length; k++) {
                if (all[k].shadowRoot) ghostCollect(all[k].shadowRoot, out, depth + 1);
              }
            } catch (e) {}
          }
          function ghostCollectShallow(out) {
            try {
              var vs = document.querySelectorAll('video');
              for (var i = 0; i < vs.length; i++) out.push(vs[i]);
            } catch (e) {}
          }
          function ghostRestoreVideo(v) {
            try {
              v.__ghostPending = false;
              if (v.__ghostSaved) {
                v.style.removeProperty('opacity');
                if (v.__ghostSaved.opacity) v.style.setProperty('opacity', v.__ghostSaved.opacity, v.__ghostSaved.priority);
                delete v.__ghostSaved;
              }
            } catch (e) {}
          }
          function ghostRemoveCanvas(c) {
            try {
              var owner = c.__ghostVideo;
              if (c.parentNode) c.parentNode.removeChild(c);
              if (owner) {
                if (owner.__ghostCanvas === c) {
                  delete owner.__ghostCanvas;
                  ghostRestoreVideo(owner);
                }
              }
            } catch (e) {}
          }
          function ghostStartObserver() {
            if (ghostObserver || typeof MutationObserver === 'undefined') return;
            try {
              ghostObserver = new MutationObserver(function () { ghostDirty = true; });
              var root = document.documentElement || document;
              if (root) ghostObserver.observe(root, { childList: true, subtree: true });
            } catch (e) { ghostObserver = null; }
          }
          function ghostStopObserver() {
            if (ghostObserver) {
              try { ghostObserver.disconnect(); } catch (e) {}
              ghostObserver = null;
            }
          }
          // 视频帧用 2D canvas 画出来（跨域流也能画，不会因 WebGL 纹理同源限制失败），
          // 再给画布单独套 SVG 滤镜；画布挂在 body 之外，所以每帧只过滤视频区域，不再重算整页。
          function ghostRender(c, v) {
            try {
              if (!v.videoWidth || v.readyState < 2) return false;
              var g = c.getContext('2d');
              if (!g) return false;
              g.clearRect(0, 0, c.width, c.height);
              // 四周超铺 1px 并配合外圈 5px 羽化遮罩，杜绝黑边和 1px 矩形框线
              g.drawImage(v, -1, -1, c.width + 2, c.height + 2);
              return true;
            } catch (e) { return false; }
          }
          function ghostScheduleDraw() {
            if (ghostDrawQueued || !ghostVideoOn) return;
            ghostDrawQueued = true;
            try {
              requestAnimationFrame(function () {
                ghostDrawQueued = false;
                if (ghostVideoOn) ghostDrawVideos();
              });
            } catch (e) { ghostDrawQueued = false; }
          }
          function ghostRefreshCache() {
            ghostRefreshTick++;
            var shallow = [];
            ghostCollectShallow(shallow);
            var els = shallow;
            var needDeep = ghostRefreshTick === 1 || (ghostRefreshTick % 5 === 0) || ghostDirty || shallow.length !== ghostLastShallowCount;
            if (needDeep) {
              ghostDirty = false;
              ghostLastShallowCount = shallow.length;
              var deep = [];
              ghostCollect(document, deep, 0);
              els = deep;
              ghostShadowVideos = [];
              for (var d = 0; d < deep.length; d++) {
                if (shallow.indexOf(deep[d]) === -1) ghostShadowVideos.push(deep[d]);
              }
            } else if (ghostShadowVideos.length) {
              els = shallow.slice();
              var keptShadow = [];
              for (var s = 0; s < ghostShadowVideos.length; s++) {
                var sv = ghostShadowVideos[s];
                if (sv && sv.isConnected) {
                  keptShadow.push(sv);
                  if (els.indexOf(sv) === -1) els.push(sv);
                }
              }
              ghostShadowVideos = keptShadow;
            }
            var list = [];
            var liveCanvases = [];
            for (var i = 0; i < els.length; i++) {
              var v = els[i];
              if (!v || !v.isConnected) continue;
              var r = v.getBoundingClientRect();
              list.push({ v: v, x: r.left, y: r.top, w: r.width, h: r.height });
              if (v.__ghostCanvas) liveCanvases.push(v.__ghostCanvas);
            }
            ghostVideoCache = list;
            // 清理孤儿画布：不在当前存活视频集合中，或所属 video 已脱离文档。
            try {
              var canvases = document.querySelectorAll('.stealth-ghost-video-canvas');
              for (var ci = 0; ci < canvases.length; ci++) {
                var canvas = canvases[ci];
                var owner = canvas.__ghostVideo;
                if (!owner || !owner.isConnected || liveCanvases.indexOf(canvas) === -1 || owner.__ghostCanvas !== canvas) {
                  ghostRemoveCanvas(canvas);
                }
              }
            } catch (e) {}
          }
          function ghostDrawVideos() {
            if (!ghostVideoOn) return;
            var list = ghostVideoCache;
            for (var i = 0; i < list.length; i++) {
              var item = list[i], v = item.v;
              try {
                if (!v || !v.isConnected) continue;
                var c = v.__ghostCanvas;
                if (!c || !c.isConnected) {
                  if (c && c.parentNode) c.parentNode.removeChild(c);
                  c = document.createElement('canvas');
                  c.className = 'stealth-ghost-video-canvas';
                  c.style.position = 'fixed';
                  c.style.pointerEvents = 'none';
                  c.style.zIndex = '2147483646';
                  c.style.filter = 'url(#stealth-ghost-filter)';
                  c.style.webkitMaskImage = 'linear-gradient(to right, transparent 0px, black 5px, black calc(100% - 5px), transparent 100%), linear-gradient(to bottom, transparent 0px, black 5px, black calc(100% - 5px), transparent 100%)';
                  c.style.webkitMaskComposite = 'source-in';
                  c.style.maskImage = c.style.webkitMaskImage;
                  c.style.maskComposite = 'intersect';
                  c.style.display = 'none';
                  c.__ghostVideo = v;
                  document.documentElement.appendChild(c);
                  v.__ghostCanvas = c;
                }
                if (c.__ghostVideo !== v) c.__ghostVideo = v;
                var focusVideoOn = document.documentElement.classList.contains('stealth-focus-video');
                var isFocusedVideo = focusVideoOn && v.getAttribute && v.getAttribute('data-stealth-focus-target') === 'video';
                // 视频聚焦激活时，只绘制被 Smart Focus 选中的主视频，隐藏页面其他广告/预览小视频画布，与灰度模式完全一致
                if (focusVideoOn && !isFocusedVideo) {
                  c.style.display = 'none';
                  ghostRestoreVideo(v);
                  continue;
                }
                var drawX = item.x, drawY = item.y, drawW = item.w, drawH = item.h;
                if (isFocusedVideo) {
                  var vw = window.innerWidth || document.documentElement.clientWidth || 0;
                  var vh = window.innerHeight || document.documentElement.clientHeight || 0;
                  if (vw >= 2 && vh >= 2) {
                    if (v.videoWidth > 0 && v.videoHeight > 0) {
                      var vr = v.videoWidth / v.videoHeight;
                      var wr = vw / vh;
                      if (wr > vr) {
                        drawH = vh; drawW = vh * vr; drawX = (vw - drawW) / 2; drawY = 0;
                      } else {
                        drawW = vw; drawH = vw / vr; drawX = 0; drawY = (vh - drawH) / 2;
                      }
                    } else {
                      drawX = 0; drawY = 0; drawW = vw; drawH = vh;
                    }
                  }
                }
                if (drawW < 2 || drawH < 2 || drawX > window.innerWidth || drawY > window.innerHeight || drawX + drawW < 0 || drawY + drawH < 0) {
                  c.style.display = 'none';
                  continue;
                }
                c.style.left = drawX + 'px';
                c.style.top = drawY + 'px';
                c.style.width = drawW + 'px';
                c.style.height = drawH + 'px';
                var dpr = Math.min(2, Math.max(1, window.devicePixelRatio || 1));
                var cw = Math.max(2, Math.min(1024, Math.round(drawW * dpr)));
                var ch = Math.max(2, Math.round(cw * (drawH / drawW)));
                if (c.width !== cw || c.height !== ch) { c.width = cw; c.height = ch; }
                if (!ghostRender(c, v)) {
                  // WebGL 不可用或帧还没好：藏起画布，恢复原视频（仍会被 body 滤镜处理，只是慢一点）。
                  c.style.display = 'none';
                  ghostRestoreVideo(v);
                  continue;
                }
                if (!v.__ghostSaved) {
                  v.__ghostSaved = { opacity: v.style.getPropertyValue('opacity'), priority: v.style.getPropertyPriority('opacity') };
                  // 用 0.002 而非 0：肉眼完全不可见，但避免 WebKit 将 video 判定为不可见而节流/锁死视频帧解码与回调
                  v.style.setProperty('opacity', '0.002', 'important');
                }
                v.__ghostLastTime = v.currentTime;
                v.__ghostFrameDirty = false;
                c.style.display = 'block';
                if (v.requestVideoFrameCallback && !v.__ghostPending) {
                  v.__ghostPending = true;
                  try {
                    v.requestVideoFrameCallback(function () {
                      v.__ghostPending = false;
                      v.__ghostFrameDirty = true;
                      ghostScheduleDraw();
                    });
                  } catch (e) { v.__ghostPending = false; }
                }
              } catch (e) {}
            }
          }
          function ghostRafLoop() {
            ghostRafId = 0;
            if (!ghostVideoOn) return;
            var list = ghostVideoCache;
            for (var i = 0; i < list.length; i++) {
              var item = list[i], v = item.v;
              if (!v || !v.isConnected) continue;
              if (v.paused || v.ended || v.readyState < 2 || !v.videoWidth) continue;
              var c = v.__ghostCanvas;
              if (!c || c.style.display === 'none') continue;
              // 只要视频在播放且时间推进（或收到帧回调），立刻按屏幕刷新率重绘，彻底避免 600ms 轮询导致的锁帧/卡成 PPT
              if (v.__ghostFrameDirty || v.currentTime !== v.__ghostLastTime) {
                v.__ghostFrameDirty = false;
                v.__ghostLastTime = v.currentTime;
                ghostRender(c, v);
              }
            }
            ghostRafId = requestAnimationFrame(ghostRafLoop);
          }
          function ghostStartVideos() {
            if (ghostVideoOn) return;
            ghostVideoOn = true;
            ghostRefreshTick = 0;
            ghostLastShallowCount = -1;
            ghostDirty = true;
            ghostStartObserver();
            ghostRefreshCache();
            ghostDrawVideos();
            if (!ghostRafId) {
              try { ghostRafId = requestAnimationFrame(ghostRafLoop); } catch (e) { ghostRafId = 0; }
            }
            ghostVideoTimer = setInterval(function () {
              if (!ghostVideoOn) return;
              ghostRefreshCache();
              ghostDrawVideos();
            }, ghostPollInterval);
          }
          function ghostStopVideos() {
            ghostVideoOn = false;
            ghostDrawQueued = false;
            if (ghostRafId) { try { cancelAnimationFrame(ghostRafId); } catch (e) {} ghostRafId = 0; }
            if (ghostVideoTimer !== null) { clearInterval(ghostVideoTimer); ghostVideoTimer = null; }
            ghostStopObserver();
            ghostRefreshCache();
            var list = ghostVideoCache;
            ghostVideoCache = [];
            for (var i = 0; i < list.length; i++) {
              var v = list[i].v;
              try {
                ghostRestoreVideo(v);
                if (v.__ghostCanvas && v.__ghostCanvas.parentNode) v.__ghostCanvas.parentNode.removeChild(v.__ghostCanvas);
                delete v.__ghostCanvas;
              } catch (e) {}
            }
            // 额外彻底清理所有残留画布（含孤儿/已脱离文档的残留）
            try {
              document.querySelectorAll('.stealth-ghost-video-canvas').forEach(function (c) { ghostRemoveCanvas(c); });
            } catch (e) {}
            ghostShadowVideos = [];
          }
          window.__stealthGhostSync = function () {
            if (!ghostVideoOn) return;
            try {
              ghostRefreshCache();
              ghostDrawVideos();
            } catch (e) {}
          };
          try {
            window.addEventListener('resize', function () {
              if (ghostVideoOn) ghostScheduleDraw();
            });
          } catch (e) {}
          window.__stealthGhost = function (modeArg, rgbOrR, sceneArg, gArg, bArg, fieldUrlArg) {
            try {
              var mode = (modeArg === true) ? 1 : (modeArg === false || modeArg === null || modeArg === undefined) ? 0 : Number(modeArg);
              if (!isFinite(mode)) mode = mode ? 1 : 0;
              mode = Math.round(mode);
              if (mode < 0 || mode > 2) mode = mode ? 1 : 0;
              window.__stealthGhostMode = mode;
              var hasG = (typeof gArg === 'number' && isFinite(gArg));
              var hasB = (typeof bArg === 'number' && isFinite(bArg));
              var threeChannel = hasG && hasB && typeof rgbOrR === 'number' && isFinite(rgbOrR);
              var cr = 0.07, cg = 0.07, cb = 0.07;
              if (threeChannel) {
                cr = Number(rgbOrR);
                cg = Number(gArg);
                cb = Number(bArg);
              } else {
                var raw = (typeof rgbOrR === 'number' && isFinite(rgbOrR)) ? Number(rgbOrR) : 0.07;
                cr = raw; cg = raw; cb = raw;
              }
              var value = 0.2126 * cr + 0.7152 * cg + 0.0722 * cb;
              ghostLineColor = value;
              // 第 6 个参数（可选）：空间拟态场 data URL；旧 2/3/5 参调用为空串 → 单色模式
              var fieldUrl = (typeof fieldUrlArg === 'string') ? fieldUrlArg : '';
              if (fieldUrl && fieldUrl.indexOf('data:image/') !== 0) fieldUrl = '';
              window.__stealthGhostFieldUrl = fieldUrl;
              // 向下兼容：只传 2 个参数时 scene 默认为 1（短视频）
              var scene = 1;
              if (typeof sceneArg === 'number' && isFinite(sceneArg)) {
                scene = Math.round(sceneArg);
              } else if (typeof sceneArg === 'string' && sceneArg !== '' && isFinite(Number(sceneArg))) {
                scene = Math.round(Number(sceneArg));
              }
              if (scene < 1 || scene > 4) scene = 1;
              window.__stealthGhostScene = scene;
              ensureStyle();
              var root = document.documentElement;
              // 三通道 RGB（含拟态采色）在小说/新闻模式下直接用同色系柔和墨色；旧单参数灰度保持黑白柔和文字
              var novelInk, newsInk;
              if (threeChannel) {
                var inkR = Math.max(0, Math.min(255, Math.round(cr * 255)));
                var inkG = Math.max(0, Math.min(255, Math.round(cg * 255)));
                var inkB = Math.max(0, Math.min(255, Math.round(cb * 255)));
                var rgbInk = 'rgba(' + inkR + ',' + inkG + ',' + inkB + ',0.90)';
                novelInk = rgbInk;
                newsInk = rgbInk;
              } else {
                novelInk = value < 0.5 ? 'rgba(22,24,28,0.88)' : 'rgba(240,242,246,0.88)';
                newsInk = value < 0.5 ? 'rgba(22,24,28,0.92)' : 'rgba(240,242,246,0.92)';
              }
              try {
                root.style.setProperty('--stealth-novel-ink', novelInk);
                root.style.setProperty('--stealth-news-ink', newsInk);
              } catch (e) {}
              if (mode === 1) {
                ensureSvg(cr, cg, cb, fieldUrl);
                root.classList.remove('stealth-dim');
                root.classList.toggle('stealth-ghost', true);
                ghostStartVideos();
              } else if (mode === 2) {
                root.classList.remove('stealth-ghost');
                root.classList.toggle('stealth-dim', true);
                ghostStopVideos();
              } else {
                root.classList.remove('stealth-ghost');
                root.classList.remove('stealth-dim');
                ghostStopVideos();
              }
              var lineArt = root.classList.contains('stealth-ghost');
              root.classList.toggle('stealth-novel', scene === 3 && !lineArt);
              root.classList.toggle('stealth-news', scene === 4 && !lineArt);
              return root.classList.contains('stealth-ghost') || root.classList.contains('stealth-dim');
            } catch (e) {
              return 'error:' + e;
            }
          };
          try {
            var postReady = function () {
              try { window.webkit.messageHandlers.ghostFrame.postMessage('ready'); } catch (e) {}
            };
            postReady();
            document.addEventListener('DOMContentLoaded', postReady);
            window.addEventListener('load', postReady);
          } catch (e) {}
        })();
        """, injectionTime: .atDocumentStart, forMainFrameOnly: false)
        config.userContentController.addUserScript(ghostScript)

        // 智能聚焦：无损抓取页面核心内容（视频 / 正文），通过属性 + 作用域 CSS 铺满窗口，不破坏 DOM 结构。
        let focusScript = WKUserScript(source: #"""
        (function () {
          if (window.__stealthFocus && window.__stealthFocus.__installed) return;
          var STYLE_ID = 'stealth-focus-style';
          var desiredOn = false;
          var desiredScene = 1;
          var active = false;
          var timer = null;
          var styleRoots = [];
          var marked = [];
          var videoTarget = null;
          var articleTarget = null;
          var boundVideo = null;
          var boundMetaHandler = null;
          var boundResizeHandler = null;
          var childFrameURL = '';
          var lastVideoRatio = -1;
          var lastArticleChars = -1;
          var articleTick = 0;
          var SCAN_INTERVAL = 900;

          var CSS_TEXT =
            'html.stealth-focus-video, html.stealth-focus-video body { background: transparent !important; background-color: transparent !important; }' +
            'html.stealth-focus-video body, html.stealth-focus-video [data-stealth-focus-keep] { visibility: hidden !important; transform: none !important; filter: none !important; -webkit-filter: none !important; perspective: none !important; contain: none !important; will-change: auto !important; overflow: visible !important; }' +
            'html.stealth-focus-video body *:not([data-stealth-focus-keep]):not([data-stealth-focus-target]):not([data-stealth-focus-target] *) { visibility: hidden !important; pointer-events: none !important; }' +
            'html.stealth-focus-video [data-stealth-focus-target="video"] { position: fixed !important; inset: 0 !important; width: 100vw !important; height: 100vh !important; max-width: 100vw !important; max-height: 100vh !important; margin: 0 !important; padding: 0 !important; border: 0 !important; outline: 0 !important; transform: none !important; z-index: 2147483640 !important; object-fit: contain !important; background: transparent !important; visibility: visible !important; }' +
            'html.stealth-focus-article, html.stealth-focus-article body { background: transparent !important; background-color: transparent !important; }' +
            'html.stealth-focus-article body *:not([data-stealth-focus-keep]):not([data-stealth-focus-target]):not([data-stealth-focus-target] *) { display: none !important; }' +
            'html.stealth-focus-article [data-stealth-focus-keep] { width: 100% !important; max-width: 100% !important; min-width: 0 !important; margin: 0 !important; padding: 0 !important; float: none !important; position: static !important; height: auto !important; max-height: none !important; overflow: visible !important; }' +
            'html.stealth-focus-article [data-stealth-focus-target="article"] { display: block !important; width: 100% !important; max-width: 100% !important; min-width: 0 !important; box-sizing: border-box !important; margin: 0 !important; padding: 28px 20px 32px !important; line-height: 1.75 !important; height: auto !important; max-height: none !important; overflow: visible !important; float: none !important; position: static !important; }';

          function ensureStyle(root) {
            try {
              var container = null;
              if (root === document) {
                container = document.head || document.documentElement;
              } else if (root && root.appendChild) {
                container = root;
              }
              if (!container || !container.querySelector) return;
              var existing = container.querySelector('#' + STYLE_ID);
              if (!existing) {
                var style = document.createElement('style');
                style.id = STYLE_ID;
                style.textContent = CSS_TEXT;
                container.appendChild(style);
              }
              if (styleRoots.indexOf(container) === -1) styleRoots.push(container);
            } catch (e) {}
          }

          function removeStyles() {
            for (var i = 0; i < styleRoots.length; i++) {
              try {
                var container = styleRoots[i];
                var style = container.querySelector ? container.querySelector('#' + STYLE_ID) : null;
                if (style && style.parentNode) style.parentNode.removeChild(style);
              } catch (e) {}
            }
            styleRoots = [];
          }

          function rootOf(el) {
            try {
              if (el && el.getRootNode) {
                var r = el.getRootNode();
                if (r && r !== document && r.nodeType === 11) return r;
              }
            } catch (e) {}
            return document;
          }

          function clearRootClasses() {
            try { document.documentElement.classList.remove('stealth-focus-video'); } catch (e) {}
            try { document.documentElement.classList.remove('stealth-focus-article'); } catch (e) {}
          }

          function clearMarks() {
            for (var i = 0; i < marked.length; i++) {
              try {
                var el = marked[i];
                if (!el) continue;
                el.removeAttribute('data-stealth-focus-keep');
                el.removeAttribute('data-stealth-focus-target');
              } catch (e) {}
            }
            marked = [];
            try {
              var leftovers = document.querySelectorAll('[data-stealth-focus-keep], [data-stealth-focus-target]');
              for (var j = 0; j < leftovers.length; j++) {
                leftovers[j].removeAttribute('data-stealth-focus-keep');
                leftovers[j].removeAttribute('data-stealth-focus-target');
              }
            } catch (e) {}
            videoTarget = null;
            articleTarget = null;
          }

          function markTarget(el, kind) {
            try {
              el.setAttribute('data-stealth-focus-target', kind);
              marked.push(el);
              var cur = el;
              var guard = 0;
              while (guard < 500) {
                guard++;
                var parent = cur.parentElement;
                if (!parent) {
                  var root = cur.getRootNode ? cur.getRootNode() : null;
                  if (root && root.host) parent = root.host;
                  else break;
                }
                if (!parent) break;
                try {
                  parent.setAttribute('data-stealth-focus-keep', '1');
                  marked.push(parent);
                } catch (e) {}
                if (parent === document.body) break;
                if (parent === document.documentElement) break;
                cur = parent;
              }
            } catch (e) {}
          }

          function postMessageSafe(payload) {
            try {
              if (window.webkit && window.webkit.messageHandlers && window.webkit.messageHandlers.smartFocus) {
                window.webkit.messageHandlers.smartFocus.postMessage(payload);
              }
            } catch (e) {}
          }

          function visibleArea(v) {
            try {
              if (!v || !v.getBoundingClientRect) return 0;
              var r = v.getBoundingClientRect();
              if (!r || r.width <= 1 || r.height <= 1) return 0;
              var vw = window.innerWidth || document.documentElement.clientWidth || 0;
              var vh = window.innerHeight || document.documentElement.clientHeight || 0;
              var x1 = Math.max(0, r.left);
              var y1 = Math.max(0, r.top);
              var x2 = Math.min(vw, r.right);
              var y2 = Math.min(vh, r.bottom);
              if (x2 <= x1 || y2 <= y1) return 0;
              return (x2 - x1) * (y2 - y1);
            } catch (e) { return 0; }
          }

          function videoScore(v) {
            if (!v) return -1;
            var score = 0;
            try {
              if (!v.paused && !v.ended) score += 100000;
              score += visibleArea(v);
              if (v.videoWidth > 0) score += 1000;
            } catch (e) {}
            return score;
          }

          function collectVideos(scope, out, depth) {
            if (!scope || depth > 8 || !scope.querySelectorAll) return;
            try {
              var vs = scope.querySelectorAll('video');
              for (var i = 0; i < vs.length; i++) {
                if (out.indexOf(vs[i]) === -1) out.push(vs[i]);
              }
              var all = scope.querySelectorAll('*');
              for (var k = 0; k < all.length; k++) {
                var el = all[k];
                if (el && el.shadowRoot) collectVideos(el.shadowRoot, out, depth + 1);
              }
            } catch (e) {}
          }

          function hostnameHas(host, suffix) {
            return host === suffix || (host.length > suffix.length && host.slice(-(suffix.length + 1)) === '.' + suffix);
          }

          function siteVideoSelectors() {
            var host = '';
            try { host = (window.location && window.location.hostname) ? window.location.hostname.toLowerCase() : ''; } catch (e) {}
            if (!host) return [];
            if (hostnameHas(host, 'douyin.com')) return ['[data-e2e="feed-active-video"] video', '.xgplayer video', 'xg-video-container video'];
            if (hostnameHas(host, 'bilibili.com')) return ['.bpx-player-video-wrap video', '#bilibili-player video', '.bilibili-player-video video'];
            if (hostnameHas(host, 'youtube.com') || hostnameHas(host, 'youtu.be')) return ['video.html5-main-video', '#movie_player video'];
            if (hostnameHas(host, 'xiaohongshu.com')) return ['.player-container video', 'xg-video-container video'];
            if (hostnameHas(host, 'weibo.com')) return ['.wbpv-tech video', '.wbpv-tech', 'video'];
            return [];
          }

          function collectBySelectors(selectors) {
            var out = [];
            for (var i = 0; i < selectors.length; i++) {
              var nodes;
              try { nodes = document.querySelectorAll(selectors[i]); } catch (e) { continue; }
              for (var j = 0; j < nodes.length; j++) {
                var node = nodes[j];
                if (!node) continue;
                if (node.tagName && node.tagName.toLowerCase() === 'video') {
                  if (out.indexOf(node) === -1) out.push(node);
                } else if (node.querySelectorAll) {
                  try {
                    var inner = node.querySelectorAll('video');
                    for (var k = 0; k < inner.length; k++) {
                      if (out.indexOf(inner[k]) === -1) out.push(inner[k]);
                    }
                  } catch (e) {}
                }
              }
            }
            return out;
          }

          function pickBestVideo(candidates) {
            var best = null;
            var bestScore = -1;
            for (var i = 0; i < candidates.length; i++) {
              var v = candidates[i];
              if (!v || !v.isConnected) continue;
              // 仅在视频真正解码出有效画面后才启用全屏聚焦，避免还没点播放/还没登录时把播放按钮或提示挡住
              if (!(v.videoWidth >= 64 && v.videoHeight >= 64 && v.readyState >= 2)) continue;
              var score = videoScore(v);
              if (score > bestScore) {
                bestScore = score;
                best = v;
              }
            }
            if (best && bestScore > 0) return best;
            return null;
          }

          function findMainVideo() {
            var siteBest = pickBestVideo(collectBySelectors(siteVideoSelectors()));
            if (siteBest) return siteBest;
            var all = [];
            collectVideos(document, all, 0);
            return pickBestVideo(all);
          }

          function urlMatchesFrame(iframeSrc, subURL) {
            if (!iframeSrc || !subURL) return false;
            try {
              var a = new URL(iframeSrc, window.location.href);
              var b = new URL(subURL, window.location.href);
              if (a.href === b.href) return true;
              if (a.origin === b.origin && a.pathname === b.pathname && a.pathname.length > 1) return true;
            } catch (e) {}
            return iframeSrc === subURL || iframeSrc.indexOf(subURL) !== -1 || subURL.indexOf(iframeSrc) !== -1;
          }

          function findVideoIframe() {
            var iframes;
            try { iframes = document.querySelectorAll('iframe'); } catch (e) { return null; }
            var best = null;
            var bestScore = -1;
            for (var i = 0; i < iframes.length; i++) {
              var f = iframes[i];
              if (!f || !f.isConnected) continue;
              var src = '';
              try { src = f.src || f.getAttribute('src') || ''; } catch (e) {}
              // 1) 同源 iframe（如腾讯体育 live-player.htm）：直接探测内部是否已有播放/就绪的视频
              try {
                var doc = f.contentDocument;
                if (doc) {
                  var inner = [];
                  collectVideos(doc, inner, 0);
                  var bestInner = pickBestVideo(inner);
                  if (bestInner) {
                    var sc = videoScore(bestInner) + 500000;
                    if (sc > bestScore) { bestScore = sc; best = f; }
                    continue;
                  }
                }
              } catch (e) {}
              // 2) 跨域 iframe：通过 Swift 从子帧上报的 URL 精准匹配
              if (childFrameURL && src && urlMatchesFrame(src, childFrameURL)) {
                var r = null;
                try { r = f.getBoundingClientRect(); } catch (e) {}
                var area = (r && r.width > 0 && r.height > 0) ? (r.width * r.height) : 1;
                var sc2 = 300000 + area;
                if (sc2 > bestScore) { bestScore = sc2; best = f; }
              }
            }
            return best;
          }

          function unbindVideoListeners() {
            if (boundVideo) {
              try {
                if (boundMetaHandler) boundVideo.removeEventListener('loadedmetadata', boundMetaHandler);
                if (boundResizeHandler) boundVideo.removeEventListener('resize', boundResizeHandler);
              } catch (e) {}
            }
            boundVideo = null;
            boundMetaHandler = null;
            boundResizeHandler = null;
          }

          function reportVideo(v) {
            if (!v) return;
            try {
              var w = Number(v.videoWidth || 0);
              var h = Number(v.videoHeight || 0);
              if (!(w >= 64) || !(h >= 64)) return;
              var ratio = w / h;
              if (!isFinite(ratio) || ratio <= 0) return;
              if (lastVideoRatio > 0 && Math.abs(ratio - lastVideoRatio) < 0.03) return;
              lastVideoRatio = ratio;
              postMessageSafe({ kind: 'video', width: Math.round(w), height: Math.round(h), aspect: ratio });
            } catch (e) {}
          }

          function bindVideoEvents(v) {
            if (boundVideo === v) return;
            unbindVideoListeners();
            boundVideo = v;
            lastVideoRatio = -1;
            boundMetaHandler = function () { reportVideo(v); };
            boundResizeHandler = function () { reportVideo(v); };
            try {
              v.addEventListener('loadedmetadata', boundMetaHandler);
              v.addEventListener('resize', boundResizeHandler);
            } catch (e) {}
            reportVideo(v);
          }

          function plainTextOf(el) {
            try {
              return String(el.textContent || '').replace(/\s+/g, '');
            } catch (e) { return ''; }
          }

          function statsOf(el) {
            if (!el || !el.textContent) return null;
            try {
              if (el.closest && el.closest('nav, aside, footer, header, form')) return null;
            } catch (e) {}
            var text = plainTextOf(el);
            var textLen = text.length;
            if (textLen < 120) return null;
            var linkLen = 0;
            try {
              var links = el.querySelectorAll('a');
              for (var i = 0; i < links.length; i++) {
                linkLen += plainTextOf(links[i]).length;
              }
            } catch (e) {}
            if (linkLen > textLen) linkLen = textLen;
            var density = textLen > 0 ? linkLen / textLen : 1;
            if (density > 0.45) return null;
            var area = 0;
            try {
              var rect = el.getBoundingClientRect();
              area = Math.max(0, rect.width) * Math.max(0, rect.height);
            } catch (e) {}
            return { el: el, textLen: textLen, density: density, score: textLen * (1 - density), area: area };
          }

          var ARTICLE_SELECTORS = ['article', 'main', '[role="main"]', '#chaptercontent', '.read-content', '.chapter-content', '.rich_media_content', '.Post-RichText', '.article-content', '.entry-content', '.markdown-body', '#article-content'];

          function findPriorityArticle() {
            for (var i = 0; i < ARTICLE_SELECTORS.length; i++) {
              var nodes;
              try { nodes = document.querySelectorAll(ARTICLE_SELECTORS[i]); } catch (e) { continue; }
              var best = null;
              for (var j = 0; j < nodes.length; j++) {
                var st = statsOf(nodes[j]);
                if (!st) continue;
                if (!best || st.score > best.score) best = st;
              }
              if (best) return best;
            }
            return null;
          }

          function findReadabilityArticle() {
            var nodes;
            try { nodes = document.querySelectorAll('div, section, article, main'); } catch (e) { return null; }
            var list = [];
            for (var i = 0; i < nodes.length; i++) {
              var el = nodes[i];
              if (!el || el === document.body || el === document.documentElement) continue;
              var st = statsOf(el);
              if (st) list.push(st);
            }
            if (!list.length) return null;
            var best = null;
            for (var k = 0; k < list.length; k++) {
              var c = list[k];
              if (!best || c.score > best.score || (Math.abs(c.score - best.score) < 0.001 && c.area < best.area)) best = c;
            }
            if (!best) return null;
            var current = best;
            var guard = 0;
            while (guard < 12) {
              guard++;
              var next = null;
              for (var m = 0; m < list.length; m++) {
                var child = list[m];
                if (child === current) continue;
                if (!current.el.contains(child.el)) continue;
                if (child.textLen < current.textLen * 0.75) continue;
                if (child.area <= 0) continue;
                if (child.area >= current.area * 0.98) continue;
                if (!next || child.area < next.area || (child.area === next.area && child.score > next.score)) next = child;
              }
              if (!next) break;
              current = next;
            }
            return current;
          }

          function findMainArticle() {
            return findPriorityArticle() || findReadabilityArticle();
          }

          function applyArticleFocus(forceScan) {
            if (!document.documentElement) return false;
            var a = articleTarget;
            var connected = false;
            try { connected = !!(a && a.isConnected); } catch (e) { connected = false; }
            if (!connected || forceScan) {
              var found = findMainArticle();
              if (!found) {
                if (articleTarget && !connected) {
                  clearMarks();
                  clearRootClasses();
                }
                return false;
              }
              a = found.el;
            }
            if (!a) return false;
            if (a !== articleTarget) {
              unbindVideoListeners();
              lastVideoRatio = -1;
              clearMarks();
              clearRootClasses();
              markTarget(a, 'article');
              articleTarget = a;
              videoTarget = null;
              lastArticleChars = -1;
            } else if (!a.hasAttribute('data-stealth-focus-target')) {
              clearMarks();
              clearRootClasses();
              markTarget(a, 'article');
              articleTarget = a;
            }
            ensureStyle(document);
            var r = rootOf(a);
            if (r !== document) ensureStyle(r);
            try {
              document.documentElement.classList.remove('stealth-focus-video');
              document.documentElement.classList.add('stealth-focus-article');
            } catch (e) {}
            var textLen = plainTextOf(a).length;
            if (textLen !== lastArticleChars) {
              lastArticleChars = textLen;
              postMessageSafe({ kind: 'article', chars: textLen });
            }
            return true;
          }

          function applyActive() {
            if (!active) return false;
            if (!document.documentElement) return false;
            if (desiredScene === 1 || desiredScene === 2) {
              var v = findMainVideo();
              var isIframeTarget = false;
              if (!v) {
                v = findVideoIframe();
                isIframeTarget = !!v;
              }
              if (!v) {
                if (videoTarget) {
                  unbindVideoListeners();
                  clearMarks();
                  clearRootClasses();
                  lastVideoRatio = -1;
                }
                return false;
              }
              var changed = (v !== videoTarget);
              if (changed) {
                unbindVideoListeners();
                clearMarks();
                clearRootClasses();
                markTarget(v, 'video');
                videoTarget = v;
                articleTarget = null;
                if (!isIframeTarget) bindVideoEvents(v);
              } else if (!v.hasAttribute('data-stealth-focus-target')) {
                clearMarks();
                clearRootClasses();
                markTarget(v, 'video');
                videoTarget = v;
                if (!isIframeTarget) bindVideoEvents(v);
              }
              ensureStyle(document);
              var root = rootOf(v);
              if (root !== document) ensureStyle(root);
              try {
                document.documentElement.classList.remove('stealth-focus-article');
                document.documentElement.classList.add('stealth-focus-video');
              } catch (e) {}
              try { if (typeof window.__stealthGhostSync === 'function') window.__stealthGhostSync(); } catch (e) {}
              if (!isIframeTarget) reportVideo(v);
              return true;
            }
            if (desiredScene === 3 || desiredScene === 4) {
              articleTick++;
              var force = (articleTick % 5 === 1);
              return applyArticleFocus(force);
            }
            cleanup();
            return false;
          }

          function stopTimer() {
            if (timer !== null) {
              try { clearInterval(timer); } catch (e) {}
              timer = null;
            }
          }

          function startTimer() {
            if (timer !== null) return;
            timer = setInterval(tick, SCAN_INTERVAL);
          }

          function tick() {
            if (!active) {
              stopTimer();
              return;
            }
            try {
              if (document.visibilityState === 'hidden') return;
            } catch (e) {}
            applyActive();
          }

          function cleanup() {
            stopTimer();
            unbindVideoListeners();
            clearMarks();
            clearRootClasses();
            removeStyles();
            lastVideoRatio = -1;
            lastArticleChars = -1;
            articleTick = 0;
          }

          function isBuiltInNovel() {
            try {
              if (typeof window.__stealthNovelLoad === 'function') return true;
              var href = String((window.location && window.location.href) || '');
              if (/novel\.html(?:[?#]|$)/i.test(href)) return true;
            } catch (e) {}
            return false;
          }

          function syncDesired() {
            if (!active || !desiredOn) return;
            ensureStyle(document);
            applyActive();
            startTimer();
          }

          window.__stealthFocus = function (onArg, sceneArg) {
            try {
              var wantOn = false;
              if (onArg === true || onArg === 1 || onArg === '1' || onArg === 'true') wantOn = true;
              else if (typeof onArg === 'number' && onArg !== 0) wantOn = true;
              else if (onArg === false || onArg === 0 || onArg === '0' || onArg === 'false' || onArg === null || onArg === undefined) wantOn = false;
              else wantOn = !!onArg;
              var scene = 1;
              if (typeof sceneArg === 'number' && isFinite(sceneArg)) scene = Math.round(sceneArg);
              else if (typeof sceneArg === 'string' && sceneArg !== '' && isFinite(Number(sceneArg))) scene = Math.round(Number(sceneArg));
              if (scene < 1 || scene > 4) scene = 1;
              desiredScene = scene;
              if (!wantOn) {
                desiredOn = false;
                active = false;
                cleanup();
                return false;
              }
              if (isBuiltInNovel()) {
                desiredOn = false;
                active = false;
                cleanup();
                return false;
              }
              desiredOn = true;
              active = true;
              ensureStyle(document);
              applyActive();
              startTimer();
              return true;
            } catch (e) {
              return false;
            }
          };
          window.__stealthFocus.__installed = true;
          window.__stealthFocusSubframe = function (url) {
            try {
              childFrameURL = String(url || '');
              if (active && desiredOn) applyActive();
              return true;
            } catch (e) { return false; }
          };
          window.__stealthFocusState = function () {
            return { on: desiredOn, scene: desiredScene, active: active, childFrameURL: childFrameURL };
          };
          try {
            document.addEventListener('DOMContentLoaded', syncDesired);
            window.addEventListener('load', syncDesired);
          } catch (e) {}
        })();
        """#, injectionTime: .atDocumentStart, forMainFrameOnly: false)
        config.userContentController.addUserScript(focusScript)
        config.userContentController.add(self, name: "smartFocus")
        config.userContentController.add(self, name: "ghostFrame")
        config.userContentController.add(self, name: "novelProgress")

        let wv = PlayerWebView(frame: content.bounds, configuration: config)
        wv.autoresizingMask = [.width, .height]
        wv.customUserAgent = "Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/18.0 Safari/605.1.15"
        wv.navigationDelegate = self
        wv.uiDelegate = self
        wv.allowsBackForwardNavigationGestures = true
        wv.setValue(false, forKey: "drawsBackground")
        content.addSubview(wv)
        webView = wv

        let strip = DragStripView(frame: NSRect(x: 0, y: content.bounds.height - 24, width: content.bounds.width, height: 24))
        strip.autoresizingMask = [.width, .minYMargin]
        content.addSubview(strip)
        dragStrip = strip

        window = w
        setupEdgeDock()
        setupHUD()
        applyScreenShareProtection()
    }

    // MARK: 窗口内悬浮胶囊 HUD

    func setupHUD() {
        guard hudPanel == nil else { return }
        let panel = HudPanel(contentRect: NSRect(x: 0, y: 0, width: 120, height: 28), styleMask: [.borderless, .nonactivatingPanel], backing: .buffered, defer: false)
        panel.level = NSWindow.Level(rawValue: NSWindow.Level.floating.rawValue + 1)
        panel.isOpaque = false
        panel.backgroundColor = .clear
        panel.hasShadow = false
        panel.ignoresMouseEvents = true
        panel.hidesOnDeactivate = false
        panel.isReleasedWhenClosed = false
        panel.isMovable = false
        panel.isMovableByWindowBackground = false
        panel.collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary, .ignoresCycle]
        panel.isFloatingPanel = true
        panel.becomesKeyOnlyIfNeeded = true
        panel.animationBehavior = .none
        panel.titleVisibility = .hidden
        panel.titlebarAppearsTransparent = true
        panel.alphaValue = 0

        let capsule = NSView(frame: NSRect(x: 0, y: 0, width: 120, height: 28))
        capsule.wantsLayer = true
        capsule.layer?.backgroundColor = NSColor(calibratedWhite: 0.06, alpha: 0.78).cgColor
        capsule.layer?.cornerRadius = 14
        capsule.layer?.masksToBounds = true
        capsule.autoresizingMask = [.width, .height]

        let label = NSTextField(labelWithString: "")
        label.font = NSFont.systemFont(ofSize: 13, weight: .medium)
        label.textColor = .white
        label.alignment = .center
        label.lineBreakMode = .byTruncatingTail
        label.drawsBackground = false
        label.isBordered = false
        label.isEditable = false
        label.isSelectable = false
        capsule.addSubview(label)
        panel.contentView = capsule
        panel.orderOut(nil)
        hudPanel = panel
        hudLabel = label
    }

    func showHUD(_ text: String) {
        guard !selftest, !text.isEmpty, let w = window else { return }
        setupHUD()
        guard let panel = hudPanel, let label = hudLabel else { return }
        hudGeneration += 1
        let generation = hudGeneration
        hudWorkItem?.cancel()
        label.stringValue = text
        label.sizeToFit()
        let textSize = label.frame.size
        let height: CGFloat = 28
        let width = max(64, ceil(textSize.width) + 28)
        let frame = w.frame
        let originX = frame.midX - width / 2
        // 主窗口顶部居中偏下
        let originY = frame.maxY - 58 - height
        panel.setFrame(NSRect(x: floor(originX), y: floor(originY), width: width, height: height), display: false)
        label.frame = NSRect(x: 14, y: (height - textSize.height) / 2, width: width - 28, height: textSize.height)
        panel.alphaValue = 0
        panel.orderFrontRegardless()
        NSAnimationContext.runAnimationGroup { context in
            context.duration = 0.12
            panel.animator().alphaValue = 1
        }
        let item = DispatchWorkItem { [weak self] in
            guard let self = self, self.hudGeneration == generation, let p = self.hudPanel else { return }
            NSAnimationContext.runAnimationGroup({ context in
                context.duration = 0.25
                p.animator().alphaValue = 0
            }, completionHandler: { [weak self] in
                guard let self = self, self.hudGeneration == generation else { return }
                self.hudPanel?.orderOut(nil)
            })
        }
        hudWorkItem = item
        DispatchQueue.main.asyncAfter(deadline: .now() + 1.3, execute: item)
    }

    func hideHUD() {
        hudGeneration += 1
        hudWorkItem?.cancel()
        hudWorkItem = nil
        hudPanel?.orderOut(nil)
    }

    // MARK: 侧边可收起微圆点栏（Edge Dot Dock）

    var interactiveActive: Bool { !clickThrough || loginModeActive }

    func edgeDockHeight(expanded: Bool) -> CGFloat {
        expanded ? kEdgeDockDotHeight + CGFloat(kEdgeDockActionCount) * kEdgeDockActionRowHeight : kEdgeDockDotHeight
    }

    func edgeDockMarkHeight() -> CGFloat {
        kEdgeDockDotHeight + CGFloat(1 + min(savedMarks.count, kEdgeDockMaxVisibleMarks)) * kEdgeDockActionRowHeight
    }

    func edgeDockTotalWidth() -> CGFloat {
        (edgeDockExpanded && markDockExpanded) ? kEdgeDockWidth * 2 : kEdgeDockWidth
    }

    func edgeDockTotalHeight() -> CGFloat {
        let mainHeight = edgeDockHeight(expanded: edgeDockExpanded)
        if edgeDockExpanded && markDockExpanded {
            return max(mainHeight, edgeDockMarkHeight())
        }
        return mainHeight
    }

    func setupEdgeDock() {
        guard let w = window, edgeDockPanel == nil else { return }
        let size = NSSize(width: edgeDockTotalWidth(), height: edgeDockTotalHeight())
        let panel = EdgeDockPanel(contentRect: NSRect(origin: .zero, size: size), styleMask: [.borderless, .nonactivatingPanel], backing: .buffered, defer: false)
        panel.level = .floating
        panel.isOpaque = false
        panel.backgroundColor = .clear
        panel.hasShadow = false
        panel.hidesOnDeactivate = false
        panel.isReleasedWhenClosed = false
        panel.isMovable = false
        panel.isMovableByWindowBackground = false
        panel.collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary, .ignoresCycle]
        panel.isFloatingPanel = true
        panel.becomesKeyOnlyIfNeeded = true
        panel.ignoresMouseEvents = false
        panel.animationBehavior = .none
        panel.titleVisibility = .hidden
        panel.titlebarAppearsTransparent = true
        panel.acceptsMouseMovedEvents = true
        panel.sharingType = hideFromScreenShare ? .none : .readOnly

        let view = EdgeDockView(frame: NSRect(origin: .zero, size: size))
        view.autoresizingMask = [.width, .height]
        view.onDrag = { [weak self] delta in self?.moveWindow(by: delta) }
        view.onDragEnd = { [weak self] in
            guard let self = self else { return }
            self.scheduleSaveFrame()
            self.flushSaveFrame()
        }
        view.onMainDotClick = { [weak self] in self?.toggleEdgeDockExpanded() }
        view.onAction = { [weak self] index in self?.handleEdgeDockAction(index) }
        view.onAddMark = { [weak self] in self?.addCurrentMark() }
        view.onMarkClick = { [weak self] index in self?.handleMarkDotClick(index) }
        view.onMarkRightClick = { [weak self] index, point in self?.showMarkContextMenu(index: index, at: point) }
        panel.contentView = view
        w.addChildWindow(panel, ordered: .above)
        edgeDockPanel = panel
        edgeDockView = view
        refreshEdgeDock()
        positionEdgeDock()
    }

    func positionEdgeDock() {
        guard let window = window, let panel = edgeDockPanel else { return }
        let markShown = edgeDockExpanded && markDockExpanded
        let width = markShown ? kEdgeDockWidth * 2 : kEdgeDockWidth
        let height = edgeDockTotalHeight()
        let size = NSSize(width: width, height: height)
        let f = window.frame
        let screen = NSScreen.screens.first(where: { $0.frame.intersects(f) })
        let visible = screen?.visibleFrame
        let onLeft = edgeDockSide == "left"

        // 先按 v0.4.0 规则算出主列贴边/内缘回退后的位置
        var mainX: CGFloat
        if onLeft {
            mainX = f.minX - kEdgeDockWidth
            if let v = visible, mainX < v.minX + 2 {
                // 贴在屏幕左边缘会出屏：自动紧贴主窗口内缘
                mainX = f.minX + 2
            }
        } else {
            mainX = f.maxX
            if let v = visible, mainX + kEdgeDockWidth > v.maxX - 2 {
                // 贴在屏幕右边缘会出屏：自动紧贴主窗口内缘
                mainX = f.maxX - kEdgeDockWidth - 2
            }
        }

        var originX: CGFloat
        var markOnLeft = false
        if markShown {
            if onLeft {
                // 左侧模式：第二列优先继续向左（外侧）；越界则翻到主列右侧
                if let v = visible, mainX - kEdgeDockWidth < v.minX + 2 {
                    markOnLeft = false
                    originX = mainX
                } else {
                    markOnLeft = true
                    originX = mainX - kEdgeDockWidth
                }
            } else {
                // 右侧模式：第二列优先继续向右（外侧）；越界则翻到主列左侧
                if let v = visible, mainX + kEdgeDockWidth * 2 > v.maxX - 2 {
                    markOnLeft = true
                    originX = mainX - kEdgeDockWidth
                } else {
                    markOnLeft = false
                    originX = mainX
                }
            }
        } else {
            originX = mainX
        }

        var originY = f.maxY - height
        if let v = visible {
            if v.width >= width + 4 {
                originX = min(max(originX, v.minX + 2), v.maxX - width - 2)
            }
            if v.height >= height + 4 {
                originY = min(max(originY, v.minY + 2), v.maxY - height - 2)
            }
        }
        let frame = NSRect(x: floor(originX), y: floor(originY), width: width, height: height)
        if panel.frame != frame {
            panel.setFrame(frame, display: true)
        }
        if let view = edgeDockView {
            if view.markColumnOnLeft != markOnLeft {
                view.markColumnOnLeft = markOnLeft
            }
            let bounds = NSRect(origin: .zero, size: size)
            if view.frame != bounds {
                view.frame = bounds
                view.needsDisplay = true
            }
            if view.isExpanded != edgeDockExpanded {
                view.isExpanded = edgeDockExpanded
            }
        }
    }

    func syncEdgeDockVisibility() {
        guard let window = window, let panel = edgeDockPanel else { return }
        if window.isVisible {
            panel.orderFrontRegardless()
        } else {
            panel.orderOut(nil)
        }
    }

    func toggleEdgeDockExpanded() {
        if edgeDockExpanded {
            // 一键全收起：主列与第二列 Mark 列同时收起，瞬间恢复成 1 颗极淡小圆点
            edgeDockExpanded = false
            markDockExpanded = false
        } else {
            edgeDockExpanded = true
            markDockExpanded = false
        }
        refreshEdgeDock()
        positionEdgeDock()
    }

    func toggleMarkDockExpanded() {
        if !edgeDockExpanded {
            edgeDockExpanded = true
            markDockExpanded = true
        } else {
            markDockExpanded.toggle()
        }
        refreshEdgeDock()
        positionEdgeDock()
    }

    func toggleEdgeDockSide() {
        edgeDockSide = edgeDockSide == "left" ? "right" : "left"
        if !selftest { defaults.set(edgeDockSide, forKey: "edgeDockSide") }
        refreshEdgeDock()
        positionEdgeDock()
        updateMenuStates()
        flash(edgeDockSide == "left" ? L("侧边小点：左侧", "Edge Dots: Left") : L("侧边小点：右侧", "Edge Dots: Right"))
    }

    func refreshEdgeDock() {
        guard let view = edgeDockView else { return }
        view.isExpanded = edgeDockExpanded
        view.markDockExpanded = edgeDockExpanded && markDockExpanded
        view.interactiveActive = interactiveActive
        view.muted = muted
        view.mainTooltip = L("拖动移动窗口 · 单击展开/收起", "Drag to Move · Click to Expand/Collapse")
        let isNovel: Bool
        if case .novel = currentSource { isNovel = true } else { isNovel = false }
        let toggleTip = interactiveActive
            ? L("恢复穿透摸鱼（⌥T）", "Back to Click-through (⌥T)")
            : L("摸鱼操作：保持伪装可点击（⌥T）", "Stealth Operate: Clickable (⌥T)")
        let disguiseTip: String
        if isNovel {
            disguiseTip = novelLogStyle
                ? L("小说皮肤：终端日志 · 点击切换（⌥G）", "Novel Skin: Terminal Log · Click to switch (⌥G)")
                : L("小说皮肤：纯净文字 · 点击切换（⌥G）", "Novel Skin: Clean Text · Click to switch (⌥G)")
        } else {
            disguiseTip = L("换伪装：线稿 / 灰度 / 原色（⌥G）", "Change Disguise: Sketch / Gray / Color (⌥G)")
        }
        let muteTip = muted ? L("取消静音（⌥M）", "Unmute (⌥M)") : L("静音（⌥M）", "Mute (⌥M)")
        let mimicTip = L("截取背后卡片拟态（⌥C）", "Capture Background Card (⌥C)")
        view.actionTooltips = [
            toggleTip,
            disguiseTip,
            muteTip,
            L("换内容：链接 / 本地视频 / 小说", "Change Content: Link / Video / Novel"),
            mimicTip,
            L("隐藏窗口并暂停（⌥H）", "Hide & Pause (⌥H)"),
            markDockExpanded
                ? L("收起收藏 Mark 列表", "Collapse Marks")
                : L("收藏 Mark 列表", "Marks List")
        ]
        let toggleSymbol = interactiveActive ? "hand.point.up.left.fill" : "hand.point.up.left"
        let disguiseSymbol: String
        if isNovel {
            disguiseSymbol = novelLogStyle ? "terminal.fill" : "book.fill"
        } else {
            switch displayMode {
            case 1: disguiseSymbol = "pencil.tip"
            case 2: disguiseSymbol = "circle.righthalf.filled"
            default: disguiseSymbol = "paintbrush.pointed.fill"
            }
        }
        view.actionSymbols = [
            toggleSymbol,
            disguiseSymbol,
            muted ? "speaker.slash.fill" : "speaker.wave.2.fill",
            "folder.fill",
            "eyedropper",
            "eye.slash.fill",
            "star.fill"
        ]
        let mimicOn = lineMode == 3 && mimicHasSample
        view.mimicActive = mimicOn
        view.mimicColor = NSColor(
            srgbRed: CGFloat(max(0.0, min(1.0, mimicLineR))),
            green: CGFloat(max(0.0, min(1.0, mimicLineG))),
            blue: CGFloat(max(0.0, min(1.0, mimicLineB))),
            alpha: 1.0
        )
        let visibleMarks = Array(savedMarks.prefix(kEdgeDockMaxVisibleMarks))
        view.markAddTooltip = L("收藏当前页面", "Mark Current Page")
        view.markBadges = visibleMarks.map { $0.badge }
        view.markTooltips = visibleMarks.map { "\($0.title) · " + L("右键可删除", "Right-click to remove") }
        let activeTarget = currentMarkTarget()
        view.activeMarkIndex = activeTarget.flatMap { target in
            visibleMarks.firstIndex(where: { $0.target == target })
        }
        view.refreshTooltip()
        view.needsDisplay = true
        positionEdgeDock()
    }

    func handleEdgeDockAction(_ index: Int) {
        switch index {
        case 1: toggleClickThrough()
        case 2: toggleGhost()
        case 3: toggleMute()
        case 4: showEdgeContentMenu()
        case 5: triggerCardMimicCapture()
        case 6: hideWindow()
        case 7: toggleMarkDockExpanded()
        default: break
        }
    }

    // MARK: 收藏 Mark（持久化 / 增删改 / 切换）

    func loadSavedMarks() {
        if selftest {
            savedMarks = []
            return
        }
        guard let data = defaults.data(forKey: kSavedMarksDefaultsKey),
              let decoded = try? JSONDecoder().decode([SavedMark].self, from: data) else {
            savedMarks = []
            return
        }
        var seen = Set<String>()
        var list: [SavedMark] = []
        for item in decoded where !item.target.isEmpty && !seen.contains(item.target) {
            seen.insert(item.target)
            list.append(item)
            if list.count >= kMaxSavedMarks { break }
        }
        savedMarks = list
    }

    func persistSavedMarks() {
        guard !selftest else { return }
        if let data = try? JSONEncoder().encode(savedMarks) {
            defaults.set(data, forKey: kSavedMarksDefaultsKey)
        }
    }

    var visibleSavedMarks: [SavedMark] {
        Array(savedMarks.prefix(kEdgeDockMaxVisibleMarks))
    }

    func currentMarkTarget() -> String? {
        guard !showingNotice else { return nil }
        switch currentSource {
        case .web(let url): return url.absoluteString
        case .video(let url): return url.path
        case .novel(let url): return url.path
        case .none: return nil
        }
    }

    /// 自动提取 1 字符极简徽标：跳过 www. 与标点，英文转大写，中文取首字
    func makeMarkBadge(from raw: String) -> String {
        var s = raw.trimmingCharacters(in: .whitespacesAndNewlines)
        if s.lowercased().hasPrefix("www.") {
            s = String(s.dropFirst(4))
        }
        for scalar in s.unicodeScalars {
            let v = scalar.value
            if (v >= 48 && v <= 57) || (v >= 65 && v <= 90) || (v >= 97 && v <= 122) {
                return String(Character(scalar)).uppercased()
            }
            if (v >= 0x4E00 && v <= 0x9FFF)
                || (v >= 0x3400 && v <= 0x4DBF)
                || (v >= 0x3040 && v <= 0x30FF)
                || (v >= 0xAC00 && v <= 0xD7AF) {
                return String(Character(scalar))
            }
        }
        return "★"
    }

    func markLocalTitle(_ url: URL) -> String {
        let name = url.deletingPathExtension().lastPathComponent.trimmingCharacters(in: .whitespacesAndNewlines)
        return name.isEmpty ? url.lastPathComponent : name
    }

    func markWebTitle(_ url: URL) -> String {
        if let t = webView?.title?.trimmingCharacters(in: .whitespacesAndNewlines), !t.isEmpty {
            return t
        }
        var host = (url.host ?? "").trimmingCharacters(in: .whitespacesAndNewlines)
        if host.lowercased().hasPrefix("www.") {
            host = String(host.dropFirst(4))
        }
        return host.isEmpty ? url.absoluteString : host
    }

    @discardableResult
    func upsertMark(target: String, title: String, sourceKind: String, sceneRaw: Int) -> (mark: SavedMark, updated: Bool) {
        let cleanTarget = target.trimmingCharacters(in: .whitespacesAndNewlines)
        var cleanTitle = title.trimmingCharacters(in: .whitespacesAndNewlines)
        if cleanTitle.isEmpty { cleanTitle = cleanTarget }
        let badge = makeMarkBadge(from: cleanTitle)
        let mark = SavedMark(target: cleanTarget, title: cleanTitle, badge: badge, sourceKind: sourceKind, sceneMode: sceneRaw)
        let existingIndex = savedMarks.firstIndex(where: { $0.target == cleanTarget })
        let updated = existingIndex != nil
        if let idx = existingIndex {
            savedMarks.remove(at: idx)
        }
        savedMarks.insert(mark, at: 0)
        if savedMarks.count > kMaxSavedMarks {
            savedMarks = Array(savedMarks.prefix(kMaxSavedMarks))
        }
        persistSavedMarks()
        return (mark, updated)
    }

    func marksDidChange() {
        persistSavedMarks()
        refreshEdgeDock()
        positionEdgeDock()
        if statusItem != nil {
            rebuildStatusMenu()
        } else {
            updateMenuStates()
        }
    }

    func addCurrentMark() {
        guard !showingNotice, let source = currentSource else {
            flash(L("当前无可收藏内容", "Nothing to mark"))
            return
        }
        let target: String
        let title: String
        let kind: String
        switch source {
        case .web(let url):
            target = url.absoluteString
            title = markWebTitle(url)
            kind = "web"
        case .video(let url):
            target = url.path
            title = markLocalTitle(url)
            kind = "video"
        case .novel(let url):
            target = url.path
            title = markLocalTitle(url)
            kind = "novel"
        }
        let result = upsertMark(target: target, title: title, sourceKind: kind, sceneRaw: sceneMode.rawValue)
        marksDidChange()
        if result.updated {
            flash(L("已更新收藏：", "Updated mark: ") + result.mark.title)
        } else {
            flash(L("已收藏：", "Marked: ") + result.mark.title)
        }
    }

    func deleteMark(target: String) {
        let before = savedMarks.count
        savedMarks.removeAll { $0.target == target }
        guard savedMarks.count != before else { return }
        marksDidChange()
        flash(L("已删除收藏", "Mark removed"))
    }

    func clearAllMarks() {
        guard !savedMarks.isEmpty else { return }
        savedMarks.removeAll()
        marksDidChange()
        flash(L("已清空收藏", "Marks cleared"))
    }

    func handleMarkDotClick(_ index: Int) {
        let visible = visibleSavedMarks
        guard index >= 0, index < visible.count else { return }
        openSavedMark(visible[index])
    }

    func showMarkContextMenu(index: Int, at screenPoint: NSPoint) {
        let visible = visibleSavedMarks
        guard index >= 0, index < visible.count else { return }
        let mark = visible[index]
        let menu = NSMenu()
        let deleteItem = NSMenuItem(title: L("删除此收藏", "Remove Mark"), action: #selector(actionDeleteMark(_:)), keyEquivalent: "")
        deleteItem.target = self
        deleteItem.representedObject = mark.target
        menu.addItem(deleteItem)
        menu.popUp(positioning: nil, at: screenPoint, in: nil)
    }

    func openSavedMark(_ mark: SavedMark) {
        let storedMode = SceneMode(rawValue: mark.sceneMode)
        switch mark.sourceKind {
        case "web":
            guard let url = URL(string: mark.target),
                  let scheme = url.scheme?.lowercased(),
                  scheme == "http" || scheme == "https" else {
                flash(L("无效链接", "Invalid link"))
                return
            }
        case "video", "novel":
            guard FileManager.default.fileExists(atPath: mark.target) else {
                flash(L("文件不存在", "File not found"))
                return
            }
        default:
            return
        }
        // 切换内容后自动收起第二列，减少遮挡
        markDockExpanded = false
        refreshEdgeDock()
        positionEdgeDock()
        switch mark.sourceKind {
        case "web":
            if let mode = storedMode, mode != sceneMode {
                setSceneMode(mode, announce: false)
            }
            if let url = URL(string: mark.target) {
                loadWeb(url)
            }
        case "video":
            if let mode = storedMode, mode != sceneMode {
                setSceneMode(mode, announce: false)
            }
            playLocalVideo(URL(fileURLWithPath: mark.target))
        case "novel":
            if let mode = storedMode, mode != sceneMode {
                setSceneMode(mode, announce: false)
            }
            openLocalNovel(URL(fileURLWithPath: mark.target))
        default:
            break
        }
        window?.orderFrontRegardless()
        refreshEdgeDock()
        positionEdgeDock()
    }

    func clearCookiesAndCache() {
        let types = WKWebsiteDataStore.allWebsiteDataTypes()
        WKWebsiteDataStore.default().removeData(ofTypes: types, modifiedSince: .distantPast) { [weak self] in
            DispatchQueue.main.async {
                guard let self = self else { return }
                self.flash(self.L("已清除登录态与缓存", "Cookies & cache cleared"))
            }
        }
    }

    func showEdgeContentMenu() {
        let menu = NSMenu()
        let link = NSMenuItem(title: L("打开 / 粘贴链接…", "Open / Paste Link…"), action: #selector(actionEdgeDockOpenLink), keyEquivalent: "")
        link.target = self
        menu.addItem(link)
        let video = NSMenuItem(title: L("打开本地视频…", "Open Local Video…"), action: #selector(actionEdgeDockOpenVideo), keyEquivalent: "")
        video.target = self
        menu.addItem(video)
        let novel = NSMenuItem(title: L("打开本地小说 (.txt)…", "Open Local Novel (.txt)…"), action: #selector(actionEdgeDockOpenNovel), keyEquivalent: "")
        novel.target = self
        menu.addItem(novel)
        menu.popUp(positioning: nil, at: NSEvent.mouseLocation, in: nil)
    }

    func moveWindow(by delta: CGSize) {
        guard let window = window else { return }
        var origin = window.frame.origin
        origin.x += delta.width
        origin.y += delta.height
        window.setFrameOrigin(origin)
        positionEdgeDock()
        scheduleSaveFrame()
    }

    func ensureVideoView() {
        if videoView != nil { return }
        let view = VideoLayerView(frame: container.bounds)
        view.autoresizingMask = [.width, .height]
        view.isHidden = true
        view.onClick = { [weak self] in
            guard let self = self, let p = self.player else { return }
            if p.timeControlStatus == .playing { p.pause() } else { p.play() }
        }
        container.addSubview(view, positioned: .below, relativeTo: dragStrip)
        videoView = view
    }

    func restoreFrame() {
        let key = "sceneFrame_\(sceneMode.rawValue)"
        if let stored = defaults.string(forKey: key) {
            let rect = NSRectFromString(stored)
            if rect.width >= 200, rect.height >= 200, NSScreen.screens.contains(where: { $0.visibleFrame.intersects(rect) }) {
                window.setFrame(rect, display: false)
                return
            }
        }
        if sceneMode == .shortVideo, let legacy = defaults.string(forKey: "frame") {
            let rect = NSRectFromString(legacy)
            if rect.width >= 200, rect.height >= 200, NSScreen.screens.contains(where: { $0.visibleFrame.intersects(rect) }) {
                window.setFrame(rect, display: false)
                return
            }
        }
        window.setFrame(defaultFrame(for: sceneMode), display: false)
    }

    func saveFrame() {
        guard !selftest, let w = window else { return }
        defaults.set(NSStringFromRect(w.frame), forKey: "sceneFrame_\(sceneMode.rawValue)")
    }

    private var pendingFrame: NSRect?
    private var frameSaveWork: DispatchWorkItem?

    /// 拖动窗口时每个鼠标事件都会触发 windowDidMove，这里合并成一次写入，避免拖动发卡。
    func scheduleSaveFrame() {
        guard !selftest, let w = window else { return }
        pendingFrame = w.frame
        frameSaveWork?.cancel()
        let work = DispatchWorkItem { [weak self] in self?.flushSaveFrame() }
        frameSaveWork = work
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.35, execute: work)
    }

    func flushSaveFrame() {
        frameSaveWork?.cancel()
        frameSaveWork = nil
        guard !selftest, let f = pendingFrame else { return }
        pendingFrame = nil
        defaults.set(NSStringFromRect(f), forKey: "sceneFrame_\(sceneMode.rawValue)")
    }

    func windowDidMove(_ notification: Notification) {
        positionEdgeDock()
        scheduleSaveFrame()
    }
    func windowDidResize(_ notification: Notification) { positionEdgeDock() }
    func windowDidEndLiveResize(_ notification: Notification) {
        positionEdgeDock()
        flushSaveFrame()
    }
    func windowDidChangeScreen(_ notification: Notification) {
        positionEdgeDock()
    }

    func windowShouldClose(_ sender: NSWindow) -> Bool {
        hideWindow()
        return false
    }

    // MARK: 状态存取

    func saveState() {
        guard !selftest else { return }
        defaults.set(Double(opacity), forKey: "opacity")
        defaults.set(clickThrough, forKey: "clickThrough")
        defaults.set(muted, forKey: "muted")
        defaults.set(displayMode, forKey: "displayMode")
        defaults.set(displayMode != 0, forKey: "ghost") // 兼容旧版本
        defaults.set(hideFromScreenShare, forKey: "hideFromScreenShare")
        defaults.set(smartFocus, forKey: "smartFocus")
        defaults.set(autoFitAspect, forKey: "autoFitAspect")
        defaults.set(lineMode, forKey: "lineMode")
        defaults.set(mimicLineR, forKey: "mimicLineR")
        defaults.set(mimicLineG, forKey: "mimicLineG")
        defaults.set(mimicLineB, forKey: "mimicLineB")
        defaults.set(mimicBgHex, forKey: "mimicBgHex")
        defaults.set(mimicHasSample, forKey: "mimicHasSample")
        defaults.set(mimicCardFieldB64, forKey: "mimicCardFieldB64")
        defaults.set(languageMode, forKey: "languageMode")
        defaults.set(edgeDockSide, forKey: "edgeDockSide")
        defaults.set(loginModeActive, forKey: "loginModeActive")
        defaults.set(loginSavedDisplayMode, forKey: "loginSavedDisplayMode")
        defaults.set(loginSavedDisplayMode != 0, forKey: "loginSavedGhost") // 兼容旧版本
        defaults.set(loginSavedClickThrough, forKey: "loginSavedClickThrough")
        defaults.set(Double(loginSavedOpacity), forKey: "loginSavedOpacity")
        // 各场景独立记忆（登录模式时不要把不透明原色写进场景记忆）
        let sceneOpacityValue = loginModeActive ? loginSavedOpacity : opacity
        let sceneDisplayValue = loginModeActive ? loginSavedDisplayMode : displayMode
        defaults.set(sceneMode.rawValue, forKey: "sceneMode")
        defaults.set(Double(sceneOpacityValue), forKey: "sceneOpacity_\(sceneMode.rawValue)")
        defaults.set(sceneDisplayValue, forKey: "sceneDisplayMode_\(sceneMode.rawValue)")
        defaults.set(newsRefreshInterval, forKey: "newsRefreshInterval")
        defaults.set(novelLogStyle, forKey: "novelLogStyle")
        defaults.set(novelProgressMap, forKey: "novelProgressMap")
        switch currentSource {
        case .web(let url):
            defaults.set("web", forKey: "srcKind")
            defaults.set(url.absoluteString, forKey: "src")
        case .video(let url):
            defaults.set("video", forKey: "srcKind")
            defaults.set(url.path, forKey: "src")
        case .novel(let url):
            defaults.set("novel", forKey: "srcKind")
            defaults.set(url.path, forKey: "src")
        case .none:
            defaults.removeObject(forKey: "srcKind")
            defaults.removeObject(forKey: "src")
        }
    }

    func restoreStateAndLoad() {
        if let kind = defaults.string(forKey: "srcKind"), let value = defaults.string(forKey: "src") {
            if kind == "web", let url = URL(string: value), let scheme = url.scheme?.lowercased(), scheme == "http" || scheme == "https" {
                loadWeb(url)
                return
            }
            if kind == "video" {
                let url = URL(fileURLWithPath: value)
                if FileManager.default.fileExists(atPath: url.path) {
                    playLocalVideo(url)
                    return
                }
            }
            if kind == "novel" {
                let url = URL(fileURLWithPath: value)
                if FileManager.default.fileExists(atPath: url.path) {
                    openLocalNovel(url)
                    return
                }
            }
        }
        showStartPage()
    }

    // MARK: 场景模式与独立记忆

    func storedSceneFrame(_ mode: SceneMode) -> NSRect? {
        if selftest { return selftestSceneFrames[mode.rawValue] }
        guard let stored = defaults.string(forKey: "sceneFrame_\(mode.rawValue)") else { return nil }
        let rect = NSRectFromString(stored)
        guard rect.width >= 200, rect.height >= 200, NSScreen.screens.contains(where: { $0.visibleFrame.intersects(rect) }) else { return nil }
        return rect
    }

    func storedSceneOpacity(_ mode: SceneMode) -> CGFloat? {
        if selftest { return selftestSceneOpacity[mode.rawValue] }
        let key = "sceneOpacity_\(mode.rawValue)"
        guard defaults.object(forKey: key) != nil else { return nil }
        let value = CGFloat(defaults.double(forKey: key))
        guard value >= 0.05 && value <= 1.0 else { return nil }
        return value
    }

    func storedSceneDisplayMode(_ mode: SceneMode) -> Int? {
        if selftest { return selftestSceneDisplayMode[mode.rawValue] }
        let key = "sceneDisplayMode_\(mode.rawValue)"
        guard defaults.object(forKey: key) != nil else { return nil }
        return max(0, min(2, defaults.integer(forKey: key)))
    }

    func persistSceneState(_ mode: SceneMode) {
        guard let w = window else { return }
        if selftest {
            selftestSceneFrames[mode.rawValue] = w.frame
            selftestSceneOpacity[mode.rawValue] = opacity
            selftestSceneDisplayMode[mode.rawValue] = displayMode
            return
        }
        defaults.set(NSStringFromRect(w.frame), forKey: "sceneFrame_\(mode.rawValue)")
        defaults.set(Double(opacity), forKey: "sceneOpacity_\(mode.rawValue)")
        defaults.set(displayMode, forKey: "sceneDisplayMode_\(mode.rawValue)")
    }

    /// 切换场景前静默退出操作态，恢复摸鱼态参数，避免把不透明原色写进旧场景记忆
    func exitInteractiveModeSilently() {
        guard loginModeActive else { return }
        loginModeActive = false
        displayMode = loginSavedDisplayMode
        clickThrough = true
        opacity = loginSavedOpacity
        if displayMode == 0 && !clickThrough && opacity >= 0.999 {
            displayMode = kDefaultDisplayMode
            clickThrough = true
            opacity = kDefaultOpacity
        }
        applyClickThrough()
        applyAlpha()
        updateStatusIcon()
    }

    func setSceneMode(_ mode: SceneMode, announce: Bool = true) {
        if mode == sceneMode {
            applyAlpha()
            applyGhost()
            positionEdgeDock()
            applyMuted()
            refreshNewsAutoRefreshTimer()
            updateMenuStates()
            if announce { flash(L("模式：", "Mode: ") + sceneTitle(mode)) }
            return
        }
        exitInteractiveModeSilently()
        // 先保存旧场景的 frame / opacity / displayMode
        frameSaveWork?.cancel()
        frameSaveWork = nil
        pendingFrame = nil
        let oldMode = sceneMode
        persistSceneState(oldMode)
        sceneMode = mode
        if !selftest { defaults.set(mode.rawValue, forKey: "sceneMode") }
        let targetFrame = storedSceneFrame(mode) ?? defaultFrame(for: mode)
        window.setFrame(targetFrame, display: true)
        let storedOpacity = storedSceneOpacity(mode) ?? mode.defaultOpacity
        opacity = min(1.0, max(0.05, storedOpacity))
        displayMode = storedSceneDisplayMode(mode) ?? mode.defaultDisplayMode
        applyAlpha()
        applyGhost()
        positionEdgeDock()
        applyMuted()
        refreshNewsAutoRefreshTimer()
        saveState()
        updateMenuStates()
        if announce { flash(L("模式：", "Mode: ") + sceneTitle(mode)) }
    }

    // MARK: 新闻模式定时静默刷新

    func refreshNewsAutoRefreshTimer() {
        let shouldRun: Bool
        if sceneMode == .news, newsRefreshInterval > 0, case .web = currentSource, !selftest, let w = window, w.isVisible {
            shouldRun = true
        } else {
            shouldRun = false
        }
        newsAutoRefreshTimer?.invalidate()
        newsAutoRefreshTimer = nil
        guard shouldRun else { return }
        let timer = Timer(timeInterval: Double(newsRefreshInterval), repeats: true) { [weak self] _ in
            guard let self = self else { return }
            guard self.sceneMode == .news, self.newsRefreshInterval > 0, case .web = self.currentSource, !self.selftest, let w = self.window, w.isVisible else {
                self.refreshNewsAutoRefreshTimer()
                return
            }
            self.webView.reload()
        }
        RunLoop.main.add(timer, forMode: .common)
        newsAutoRefreshTimer = timer
    }

    func setNewsRefreshInterval(_ seconds: Int, announce: Bool = true) {
        let allowed = [0, 60, 180, 300]
        newsRefreshInterval = allowed.contains(seconds) ? seconds : 0
        if !selftest { defaults.set(newsRefreshInterval, forKey: "newsRefreshInterval") }
        refreshNewsAutoRefreshTimer()
        saveState()
        updateMenuStates()
        if announce {
            if newsRefreshInterval == 0 {
                flash(L("新闻定时刷新：关闭", "News auto-refresh: Off"))
            } else {
                flash(L("新闻定时刷新：每 \(newsRefreshInterval / 60) 分钟", "News auto-refresh: every \(newsRefreshInterval / 60) min"))
            }
        }
    }

    // MARK: 本地 .txt 小说阅读器

    func openLocalNovelPanel() {
        let panel = NSOpenPanel()
        panel.canChooseFiles = true
        panel.canChooseDirectories = false
        panel.allowsMultipleSelection = false
        panel.allowedContentTypes = [.plainText]
        panel.message = L("选择本地小说 txt 文件", "Choose a local novel (.txt file)")
        NSApp.activate(ignoringOtherApps: true)
        if panel.runModal() == .OK, let url = panel.url {
            openLocalNovel(url)
        }
    }

    func openLocalNovel(_ url: URL) {
        let fileManager = FileManager.default
        guard fileManager.fileExists(atPath: url.path) else {
            flash(L("文件不存在", "File not found"))
            return
        }
        guard url.pathExtension.lowercased() == "txt" else {
            flash(L("只支持 txt 小说", "Only .txt novels are supported"))
            return
        }
        guard let data = try? Data(contentsOf: url) else {
            flash(L("读取失败", "Failed to read file"))
            return
        }
        let text = decodeNovelData(data)
        let wasNovelScene = sceneMode == .novel
        stopVideo()
        pauseWebMedia()
        if !wasNovelScene { setSceneMode(.novel, announce: false) }
        currentSource = .novel(url)
        novelCurrentURL = url
        novelText = text
        novelContentInjected = false
        showingNotice = false
        webView.isHidden = false
        if let page = Bundle.main.url(forResource: "novel", withExtension: "html") {
            webView.loadFileURL(page, allowingReadAccessTo: page.deletingLastPathComponent())
        } else {
            log("novel.html missing in bundle")
            webView.loadHTMLString(fallbackNovelHTML(title: url.deletingPathExtension().lastPathComponent, text: text), baseURL: nil)
        }
        applyAlpha()
        saveState()
        window.orderFrontRegardless()
        applyGhost()
        applyMuted()
        refreshNewsAutoRefreshTimer()
        refreshEdgeDock()
    }

    func fallbackNovelHTML(title: String, text: String) -> String {
        func escapeHTML(_ value: String) -> String {
            value.replacingOccurrences(of: "&", with: "&amp;")
                .replacingOccurrences(of: "<", with: "&lt;")
                .replacingOccurrences(of: ">", with: "&gt;")
        }
        return "<!doctype html><html><head><meta charset='utf-8'><style>html,body{margin:0;height:100%;background:transparent;color:rgba(240,242,246,0.88);font-family:-apple-system,'PingFang SC',sans-serif}pre{white-space:pre-wrap;padding:18px;font-size:15px;line-height:1.8}</style></head><body><pre>\(escapeHTML(title))\n\n\(escapeHTML(text))</pre></body></html>"
    }

    /// 依次尝试 UTF-8 → UTF-16 → GB18030 → GBK → ISO-Latin-1，避免中文网络小说乱码
    func decodeNovelData(_ data: Data) -> String {
        if data.isEmpty { return "" }
        if let s = String(data: data, encoding: .utf8) { return stripLeadingBOM(s) }
        if let s = decodeUTF16NovelData(data) { return stripLeadingBOM(s) }
        let gb18030Raw = CFStringConvertEncodingToNSStringEncoding(CFStringEncoding(CFStringEncodings.GB_18030_2000.rawValue))
        if let s = String(data: data, encoding: String.Encoding(rawValue: gb18030Raw)) { return stripLeadingBOM(s) }
        let gbkRaw = CFStringConvertEncodingToNSStringEncoding(CFStringEncoding(CFStringEncodings.GBK_95.rawValue))
        if let s = String(data: data, encoding: String.Encoding(rawValue: gbkRaw)) { return stripLeadingBOM(s) }
        if let s = String(data: data, encoding: .isoLatin1) { return s }
        return String(decoding: data, as: UTF8.self)
    }

    func stripLeadingBOM(_ s: String) -> String {
        if s.hasPrefix("\u{FEFF}") { return String(s.dropFirst()) }
        return s
    }

    func decodeUTF16NovelData(_ data: Data) -> String? {
        guard data.count >= 2 else { return nil }
        let b0 = data[data.startIndex]
        let b1 = data[data.startIndex + 1]
        if (b0 == 0xFF && b1 == 0xFE) || (b0 == 0xFE && b1 == 0xFF) {
            return String(data: data, encoding: .utf16)
        }
        guard data.count % 2 == 0 else { return nil }
        let sampleLength = min(data.count, 512)
        var nullCount = 0
        var idx = data.startIndex
        for _ in 0..<sampleLength {
            if data[idx] == 0 { nullCount += 1 }
            idx += 1
        }
        if Double(nullCount) / Double(sampleLength) > 0.15 {
            if let s = String(data: data, encoding: .utf16LittleEndian), looksLikeNovelText(s) { return s }
        }
        if b0 != 0 && b1 != 0 {
            if let s = String(data: data, encoding: .utf16LittleEndian), looksLikeNovelText(s) { return s }
            if let s = String(data: data, encoding: .utf16BigEndian), looksLikeNovelText(s) { return s }
        }
        return nil
    }

    func looksLikeNovelText(_ s: String) -> Bool {
        if s.isEmpty { return false }
        var good = 0
        var total = 0
        for scalar in s.unicodeScalars {
            total += 1
            let v = scalar.value
            if v == 0x0A || v == 0x0D || v == 0x09 || v == 0xFEFF { good += 1; continue }
            if v >= 0x20 && v <= 0x7E { good += 1; continue }
            if v >= 0x4E00 && v <= 0x9FFF { good += 1; continue }
            if v >= 0x3400 && v <= 0x4DBF { good += 1; continue }
            if v >= 0x3000 && v <= 0x303F { good += 1; continue }
            if v >= 0xFF00 && v <= 0xFFEF { good += 1; continue }
            if v >= 0x2000 && v <= 0x206F { good += 1; continue }
            if v == 0x00A0 || v == 0x00B7 || v == 0x2013 || v == 0x2014 || v == 0x2018 || v == 0x2019 || v == 0x201C || v == 0x201D || v == 0x2026 { good += 1; continue }
        }
        return total > 0 && Double(good) / Double(total) >= 0.85
    }

    /// 把 Swift 字符串安全编码成 JS 字面量（JSON 序列化）
    func jsonLiteral(_ value: String) -> String {
        guard let data = try? JSONSerialization.data(withJSONObject: [value], options: []),
              let raw = String(data: data, encoding: .utf8),
              raw.count >= 2 else { return "\"\"" }
        let start = raw.index(after: raw.startIndex)
        let end = raw.index(before: raw.endIndex)
        var literal = String(raw[start..<end])
        literal = literal.replacingOccurrences(of: "\u{2028}", with: "\\u2028")
        literal = literal.replacingOccurrences(of: "\u{2029}", with: "\\u2029")
        return literal
    }

    func handleNovelMessage(_ body: Any) {
        if let text = body as? String, let data = text.data(using: .utf8), let object = try? JSONSerialization.jsonObject(with: data, options: []) {
            handleNovelMessage(object)
            return
        }
        guard let dict = body as? [String: Any] else { return }
        let ready = (dict["ready"] as? Bool) ?? ((dict["ready"] as? NSNumber)?.boolValue ?? false)
        if ready {
            if !novelContentInjected { injectNovelContent() }
            return
        }
        var ratioValue: Double?
        if let number = dict["ratio"] as? NSNumber {
            ratioValue = number.doubleValue
        } else if let doubleValue = dict["ratio"] as? Double {
            ratioValue = doubleValue
        }
        if let ratio = ratioValue, ratio.isFinite {
            guard case .novel(let url) = currentSource else { return }
            let clamped = max(0.0, min(1.0, ratio))
            novelProgressMap[url.path] = clamped
            if !selftest { defaults.set(novelProgressMap, forKey: "novelProgressMap") }
        }
    }

    func injectNovelContent() {
        guard case .novel(let url) = currentSource else { return }
        let title = url.deletingPathExtension().lastPathComponent
        let progress = novelProgressMap[url.path] ?? 0.0
        let safeProgress = progress.isFinite ? progress : 0.0
        let isDark = ghostLineColor() > 0.5
        let js = """
        (function () {
          if (typeof window.__stealthNovelLoad !== 'function') return false;
          window.__stealthNovelLoad(\(jsonLiteral(title)), \(jsonLiteral(novelText)), \(String(format: "%.6f", safeProgress)), \(isDark ? "true" : "false"), \(novelLogStyle ? "true" : "false"));
          return true;
        })()
        """
        webView?.evaluateJavaScript(js) { [weak self] result, _ in
            DispatchQueue.main.async {
                guard let self = self, case .novel(let current) = self.currentSource, current == url else { return }
                let ok = (result as? Bool) == true || ((result as? NSNumber)?.boolValue ?? false)
                if ok { self.novelContentInjected = true }
            }
        }
    }

    // MARK: 透明度 / 穿透 / 显示隐藏

    func applyAlpha() {
        guard let window = window else { return }
        window.alphaValue = showingNotice ? kNoticeAlpha : opacity
    }

    func applyClickThrough() {
        window?.ignoresMouseEvents = clickThrough
    }

    // MARK: 防投屏 / 防录屏隐身

    func applyScreenShareProtection() {
        let type: NSWindow.SharingType = hideFromScreenShare ? .none : .readOnly
        window?.sharingType = type
        edgeDockPanel?.sharingType = type
        hudPanel?.sharingType = type
    }

    func toggleScreenShareProtection() {
        hideFromScreenShare.toggle()
        applyScreenShareProtection()
        saveState()
        updateMenuStates()
        flash(hideFromScreenShare ? L("防投屏隐身：开", "Screen-share stealth: On") : L("防投屏隐身：关", "Screen-share stealth: Off"))
    }

    private func leaveInteractiveForManualAdjust() {
        guard loginModeActive else { return }
        loginModeActive = false
        clickThrough = true
        applyClickThrough()
    }

    func setOpacity(_ value: CGFloat, quiet: Bool = false) {
        if loginModeActive { leaveInteractiveForManualAdjust() }
        let stepped = (value * 20).rounded() / 20
        opacity = min(1.0, max(0.05, stepped))
        applyAlpha()
        updateStatusIcon()
        saveState()
        updateMenuStates()
        if !quiet { flash("\(Int((opacity * 100).rounded()))%") }
    }

    func stepOpacity(_ delta: CGFloat) {
        setOpacity(opacity + delta)
    }

    /// ⌥T / 侧边第 1 颗小点：摸鱼态下操作（保持当前线稿/拟态/灰度与透明度不变，仅开关穿透并自动让 Smart Focus 让路）
    func toggleClickThrough() {
        if loginModeActive {
            toggleLoginMode()
            return
        }
        clickThrough.toggle()
        applyClickThrough()
        applySmartFocus()
        if !clickThrough {
            NSApp.activate(ignoringOtherApps: true)
            window.makeKeyAndOrderFront(nil)
        }
        saveState()
        updateStatusIcon()
        updateMenuStates()
        positionEdgeDock()
        syncEdgeDockVisibility()
        refreshEdgeDock()
        flash(clickThrough
            ? L("摸鱼态：穿透隐身", "Stealth: Click-through")
            : L("摸鱼操作：保持伪装可点击", "Stealth Operate: Clickable"))
    }

    func showWindow() {
        if !clickThrough {
            NSApp.activate(ignoringOtherApps: true)
            window.makeKeyAndOrderFront(nil)
        } else {
            window.orderFrontRegardless()
        }
        // 窗口重新可见后恢复魔术布、网页视频轮询与本地 ghostTimer
        applyGhost()
        applyMuted()
        refreshNewsAutoRefreshTimer()
        positionEdgeDock()
        syncEdgeDockVisibility()
        updateMenuStates()
    }

    func hideWindow() {
        pauseMedia()
        if case .novel = currentSource {
            webView?.evaluateJavaScript("window.__stealthNovelPauseAutoScroll && window.__stealthNovelPauseAutoScroll()", completionHandler: nil)
        }
        hideHUD()
        if edgeDockExpanded {
            edgeDockExpanded = false
        }
        markDockExpanded = false
        refreshEdgeDock()
        window.orderOut(nil)
        syncEdgeDockVisibility()
        // 窗口隐藏后停止本地 ghostTimer、网页魔术布视频轮询与新闻定时刷新
        newsAutoRefreshTimer?.invalidate()
        newsAutoRefreshTimer = nil
        applyGhost()
        refreshNewsAutoRefreshTimer()
        updateMenuStates()
    }

    func toggleVisibility() {
        if window.isVisible { hideWindow() } else { showWindow() }
    }

    /// 在主 frame 以及所有跨进程 iframe（ghostFrames）里执行脚本。
    func evaluateInAllFrames(_ js: String) {
        webView?.evaluateJavaScript(js, completionHandler: nil)
        for frame in ghostFrames where !frame.isMainFrame {
            webView?.evaluateJavaScript(js, in: frame, in: .page, completionHandler: nil)
        }
    }

    func pauseWebMedia() {
        let js = """
        (function () {
          var list = [];
          if (typeof window.__stealthCollectMedia === 'function') {
            try { list = window.__stealthCollectMedia(document) || []; } catch (e) { list = []; }
          }
          if (!list.length) {
            try { list = Array.prototype.slice.call(document.querySelectorAll('video,audio')); } catch (e) { list = []; }
          }
          for (var i = 0; i < list.length; i++) {
            try { list[i].pause(); } catch (e) {}
          }
        })();
        """
        evaluateInAllFrames(js)
    }

    func pauseMedia() {
        player?.pause()
        pauseWebMedia()
    }

    func mutedSyncJS() -> String {
        let flag = muted ? "true" : "false"
        return """
        (function () {
          window.__stealthMuted = \(flag);
          if (typeof window.__stealthApplyMute === 'function') {
            window.__stealthApplyMute(\(flag));
            return true;
          }
          var list = document.querySelectorAll('video,audio');
          for (var i = 0; i < list.length; i++) {
            try { list[i].muted = \(flag); } catch (e) {}
          }
          return false;
        })()
        """
    }

    func applyMutedToFrame(_ frame: WKFrameInfo?) {
        let js = mutedSyncJS()
        if let frame = frame {
            if frame.isMainFrame {
                webView?.evaluateJavaScript(js, completionHandler: nil)
            } else {
                webView?.evaluateJavaScript(js, in: frame, in: .page, completionHandler: nil)
            }
        } else {
            webView?.evaluateJavaScript(js, completionHandler: nil)
        }
    }

    func applyMuted() {
        player?.isMuted = muted
        applyMutedToFrame(nil)
        for frame in ghostFrames where !frame.isMainFrame {
            applyMutedToFrame(frame)
        }
        refreshEdgeDock()
    }

    func setMuted(_ value: Bool, announce: Bool = true) {
        muted = value
        applyMuted()
        saveState()
        updateMenuStates()
        if announce { flash(muted ? L("已静音", "Muted") : L("已开声音", "Sound On")) }
    }

    func toggleMute() {
        setMuted(!muted)
    }

    // MARK: 智能聚焦（网页核心内容抓取 + 真实比例自适应）

    /// 网页聚焦是否生效：用户开关 + 穿透态 + 非登录模式 + 非通知/首页；本地 novel.html 不参与网页聚焦提取
    func effectiveSmartFocus() -> Bool {
        guard smartFocus, clickThrough, !loginModeActive, !showingNotice else { return false }
        if case .novel = currentSource { return false }
        return true
    }

    func setSmartFocus(_ value: Bool, announce: Bool = true) {
        smartFocus = value
        if !selftest { defaults.set(smartFocus, forKey: "smartFocus") }
        applySmartFocus()
        saveState()
        updateMenuStates()
        if announce { flash(smartFocus ? L("智能聚焦：开", "Smart Focus: On") : L("智能聚焦：关", "Smart Focus: Off")) }
    }

    func toggleSmartFocus() {
        setSmartFocus(!smartFocus)
    }

    func setAutoFitAspect(_ value: Bool, announce: Bool = true) {
        autoFitAspect = value
        if !selftest { defaults.set(autoFitAspect, forKey: "autoFitAspect") }
        saveState()
        updateMenuStates()
        if announce { flash(autoFitAspect ? L("自动贴合比例：开", "Auto-Fit: On") : L("自动贴合比例：关", "Auto-Fit: Off")) }
    }

    func toggleAutoFitAspect() {
        setAutoFitAspect(!autoFitAspect)
    }

    /// 统一把当前聚焦状态同步到页面主文档与各 iframe 帧
    func applySmartFocus() {
        guard !(webView?.isHidden ?? true) else { return }
        applySmartFocusJS(frame: nil, attempt: 0)
        for frame in ghostFrames where !frame.isMainFrame {
            applySmartFocusJS(frame: frame, attempt: 0)
        }
    }

    private func applySmartFocusJS(frame: WKFrameInfo?, attempt: Int) {
        let targetScene = sceneMode.rawValue
        let windowVisible = selftest || (window?.isVisible ?? false)
        let active = effectiveSmartFocus() && windowVisible
        let flag = active ? "true" : "false"
        let js = "(function(){ if (typeof window.__stealthFocus !== 'function') return false; window.__stealthFocus(\(flag), \(targetScene)); return true; })()"
        let handle: (Bool) -> Void = { [weak self] applied in
            guard let self = self else { return }
            // 只有在“需要开启聚焦”且脚本尚未就绪时才重试；关闭聚焦调用一次即可。
            guard active, !applied, attempt < 8 else { return }
            let stillSameScene = self.sceneMode.rawValue == targetScene
            let stillActive = self.effectiveSmartFocus() && (self.selftest || (self.window?.isVisible ?? false))
            guard stillSameScene, stillActive, !(self.webView?.isHidden ?? false) else { return }
            DispatchQueue.main.asyncAfter(deadline: .now() + 0.35) { [weak self] in
                guard let self = self else { return }
                guard self.sceneMode.rawValue == targetScene, self.effectiveSmartFocus(), !(self.webView?.isHidden ?? false) else { return }
                self.applySmartFocusJS(frame: frame, attempt: attempt + 1)
            }
        }
        if let frame = frame {
            webView?.evaluateJavaScript(js, in: frame, in: .page) { result in
                switch result {
                case .success(let value):
                    let ok = (value as? Bool) == true || ((value as? NSNumber)?.boolValue ?? false)
                    handle(ok)
                case .failure:
                    handle(false)
                }
            }
        } else {
            webView?.evaluateJavaScript(js) { result, _ in
                handle((result as? Bool) == true)
            }
        }
    }

    func handleSmartFocusMessage(_ body: Any, frame: WKFrameInfo? = nil) {
        if let text = body as? String, let data = text.data(using: .utf8), let object = try? JSONSerialization.jsonObject(with: data, options: []) {
            handleSmartFocusMessage(object, frame: frame)
            return
        }
        guard let dict = body as? [String: Any] else { return }
        let kind = (dict["kind"] as? String) ?? ""
        if kind == "video" {
            if let frame = frame, !frame.isMainFrame, let subURL = frame.request.url?.absoluteString, !subURL.isEmpty {
                let notifyJS = "window.__stealthFocusSubframe && window.__stealthFocusSubframe(\(jsonLiteral(subURL)))"
                DispatchQueue.main.async { [weak self] in
                    self?.webView?.evaluateJavaScript(notifyJS, completionHandler: nil)
                }
            }
            var aspect: CGFloat?
            let width = (dict["width"] as? NSNumber)?.doubleValue ?? (dict["width"] as? Double)
            let height = (dict["height"] as? NSNumber)?.doubleValue ?? (dict["height"] as? Double)
            if let w = width, let h = height, w >= 64, h >= 64 {
                aspect = CGFloat(w / h)
            } else if let a = (dict["aspect"] as? NSNumber)?.doubleValue ?? (dict["aspect"] as? Double), a.isFinite, a > 0 {
                aspect = CGFloat(a)
            }
            if let aspect = aspect {
                DispatchQueue.main.async { [weak self] in
                    self?.fitWindowToAspect(aspect)
                }
            }
        }
        // article 消息仅用于观测正文字数，不触发窗口调整
    }

    /// 纯计算：根据视频真实宽高比算出贴合窗口的 frame（保持右下角锚点，钳制在可见屏幕内）
    func computeFittedFrame(current: NSRect, aspect rawAspect: CGFloat, visibleScreen: NSRect) -> NSRect {
        guard rawAspect.isFinite, rawAspect > 0 else { return current }
        let aspect = min(max(rawAspect, 0.42), 2.40)
        var width: CGFloat = current.width
        var height: CGFloat = current.height
        let maxVisibleW = max(120, visibleScreen.width - 40)
        let maxVisibleH = max(120, visibleScreen.height - 40)
        if aspect < 0.85 {
            // 竖屏：目标高度优先，再反算宽度并保证不超出屏幕
            let targetHeight = min(max(current.height, 460), min(680, visibleScreen.height - 60))
            height = targetHeight
            width = min(max((height * aspect).rounded(), 240), 480)
            height = (width / aspect).rounded()
            if height > maxVisibleH {
                height = maxVisibleH
                width = max(60, (height * aspect).rounded())
            }
        } else if aspect > 1.15 {
            // 横屏：目标宽度优先，再反算高度并保证不超出屏幕
            let targetWidth = min(max(current.width, 460), min(660, visibleScreen.width - 80))
            width = targetWidth
            height = min(max((width / aspect).rounded(), 220), 460)
            width = (height * aspect).rounded()
            if width > maxVisibleW {
                width = maxVisibleW
                height = max(60, (width / aspect).rounded())
            }
        } else {
            // 近方形：以较短边为基准边，按 aspect 计算宽高
            let base = min(max(min(current.width, current.height), 340), 480)
            if aspect >= 1 {
                height = base.rounded()
                width = (height * aspect).rounded()
            } else {
                width = base.rounded()
                height = (width / aspect).rounded()
            }
            if width > maxVisibleW {
                width = maxVisibleW
                height = (width / aspect).rounded()
            }
            if height > maxVisibleH {
                height = maxVisibleH
                width = (height * aspect).rounded()
            }
        }
        // 锚点稳定：保持窗口右下角 (maxX, minY) 不变
        var originX = current.maxX - width
        var originY = current.minY
        // 钳制在 visibleScreen 内，绝不跳出屏幕
        let minX = visibleScreen.minX
        let maxX = max(minX, visibleScreen.maxX - width)
        let minY = visibleScreen.minY
        let maxY = max(minY, visibleScreen.maxY - height)
        originX = min(max(originX, minX), maxX)
        originY = min(max(originY, minY), maxY)
        return NSRect(x: originX.rounded(), y: originY.rounded(), width: width, height: height)
    }

    func aspectLabel(_ aspect: CGFloat) -> String {
        let clamped = min(max(aspect, 0.42), 2.40)
        let candidates: [(CGFloat, String)] = [
            (16.0 / 9.0, "16:9"),
            (9.0 / 16.0, "9:16"),
            (4.0 / 3.0, "4:3"),
            (3.0 / 4.0, "3:4"),
            (21.0 / 9.0, "21:9"),
            (1.0, "1:1")
        ]
        for (ratio, label) in candidates where abs(clamped - ratio) < 0.03 {
            return label
        }
        return String(format: "%.2f", aspect)
    }

    func fitWindowToAspect(_ aspect: CGFloat, announce: Bool = true) {
        guard smartFocus, autoFitAspect, !loginModeActive, !showingNotice, !selftest else { return }
        guard aspect.isFinite, aspect > 0, let window = window else { return }
        let current = window.frame
        let screen = NSScreen.screens.first(where: { $0.frame.intersects(current) }) ?? NSScreen.main ?? NSScreen.screens.first
        let visible = screen?.visibleFrame ?? NSRect(x: 0, y: 0, width: 1440, height: 900)
        let fitted = computeFittedFrame(current: current, aspect: aspect, visibleScreen: visible)
        if abs(fitted.width - current.width) <= 6 && abs(fitted.height - current.height) <= 6 { return }
        window.setFrame(fitted, display: true, animate: false)
        positionEdgeDock()
        scheduleSaveFrame()
        if announce { flash(L("已贴合 \(aspectLabel(aspect))", "Fitted to \(aspectLabel(aspect))")) }
    }

    // MARK: 魔术布（线稿层）

    /// 纯计算：从用户吸管采到的背景色提取三通道拟态线稿色与背景/线条 HEX
    func computeMimicLineRGB(from color: NSColor) -> (r: Double, g: Double, b: Double, bgHex: String, lineHex: String, isDarkBg: Bool) {
        let srgb = color.usingColorSpace(.sRGB) ?? color
        var rComp: CGFloat = 0.5
        var gComp: CGFloat = 0.5
        var bComp: CGFloat = 0.5
        var aComp: CGFloat = 1.0
        srgb.getRed(&rComp, green: &gComp, blue: &bComp, alpha: &aComp)
        let br = max(0.0, min(1.0, Double(rComp)))
        let bg = max(0.0, min(1.0, Double(gComp)))
        let bb = max(0.0, min(1.0, Double(bComp)))

        let lum = 0.2126 * br + 0.7152 * bg + 0.0722 * bb
        var hComp: CGFloat = 0
        var sComp: CGFloat = 0
        var vComp: CGFloat = 0
        var hAlpha: CGFloat = 1.0
        srgb.getHue(&hComp, saturation: &sComp, brightness: &vComp, alpha: &hAlpha)
        let hue = Double(hComp)
        let sat = max(0.0, min(1.0, Double(sComp)))

        let outS: Double
        let outB: Double
        if lum >= 0.50 {
            // 浅色背景：保留原色相，压成柔和深色伪装线
            if sat < 0.08 {
                outS = 0.04
                outB = 0.16
            } else {
                outS = min(max(sat * 1.15, 0.18), 0.48)
                outB = max(0.14, min(0.28, 0.26 - (lum - 0.5) * 0.16))
            }
        } else {
            // 深色背景：保留原色相，提成柔和亮色伪装线
            if sat < 0.08 {
                outS = 0.05
                outB = 0.76
            } else {
                outS = min(max(sat * 1.10, 0.16), 0.44)
                outB = min(0.84, max(0.68, 0.72 + (0.5 - lum) * 0.20))
            }
        }

        let outColor = NSColor(hue: CGFloat(hue), saturation: CGFloat(outS), brightness: CGFloat(outB), alpha: 1.0)
            .usingColorSpace(.sRGB) ?? NSColor(srgbRed: CGFloat(outB), green: CGFloat(outB), blue: CGFloat(outB), alpha: 1.0)
        var outRComp: CGFloat = 0
        var outGComp: CGFloat = 0
        var outBComp: CGFloat = 0
        var outAlpha: CGFloat = 1.0
        outColor.getRed(&outRComp, green: &outGComp, blue: &outBComp, alpha: &outAlpha)
        let outR = max(0.0, min(1.0, Double(outRComp)))
        let outG = max(0.0, min(1.0, Double(outGComp)))
        let outBValue = max(0.0, min(1.0, Double(outBComp)))

        func hexString(_ r: Double, _ g: Double, _ b: Double) -> String {
            func channel(_ value: Double) -> Int {
                max(0, min(255, Int((value * 255.0).rounded())))
            }
            return String(format: "#%02X%02X%02X", channel(r), channel(g), channel(b))
        }
        return (
            r: outR,
            g: outG,
            b: outBValue,
            bgHex: hexString(br, bg, bb),
            lineHex: hexString(outR, outG, outBValue),
            isDarkBg: lum < 0.50
        )
    }

    /// 纯 Swift 版拟态配色（与 computeMimicLineRGB 同规则，避免逐像素创建 NSColor，O(1) 无分配）
    func mimicLineColorSRGB(r inR: Double, g inG: Double, b inB: Double) -> (r: Double, g: Double, b: Double, isDarkBg: Bool) {
        let br = max(0.0, min(1.0, inR))
        let bg = max(0.0, min(1.0, inG))
        let bb = max(0.0, min(1.0, inB))
        let lum = 0.2126 * br + 0.7152 * bg + 0.0722 * bb
        let maxC = max(br, max(bg, bb))
        let minC = min(br, min(bg, bb))
        let delta = maxC - minC
        let sat = maxC > 0.00001 ? delta / maxC : 0.0
        var hue = 0.0
        if delta > 0.00001 {
            if maxC == br {
                hue = (bg - bb) / delta
                if hue < 0 { hue += 6.0 }
            } else if maxC == bg {
                hue = (bb - br) / delta + 2.0
            } else {
                hue = (br - bg) / delta + 4.0
            }
            hue /= 6.0
            if hue < 0 { hue += 1.0 }
            if hue >= 1 { hue -= 1.0 }
        }
        let outS: Double
        let outB: Double
        if lum >= 0.50 {
            if sat < 0.08 {
                outS = 0.04
                outB = 0.16
            } else {
                outS = min(max(sat * 1.15, 0.18), 0.48)
                outB = max(0.14, min(0.28, 0.26 - (lum - 0.5) * 0.16))
            }
        } else {
            if sat < 0.08 {
                outS = 0.05
                outB = 0.76
            } else {
                outS = min(max(sat * 1.10, 0.16), 0.44)
                outB = min(0.84, max(0.68, 0.72 + (0.5 - lum) * 0.20))
            }
        }
        // HSV -> RGB
        let c = outB * outS
        let h6 = hue * 6.0
        let hMod = h6.truncatingRemainder(dividingBy: 2.0)
        let x = c * (1.0 - abs(hMod - 1.0))
        var rr = 0.0, gg = 0.0, bv = 0.0
        switch Int(h6) {
        case 0: rr = c; gg = x; bv = 0
        case 1: rr = x; gg = c; bv = 0
        case 2: rr = 0; gg = c; bv = x
        case 3: rr = 0; gg = x; bv = c
        case 4: rr = x; gg = 0; bv = c
        default: rr = c; gg = 0; bv = x
        }
        let m = outB - c
        return (
            r: max(0.0, min(1.0, rr + m)),
            g: max(0.0, min(1.0, gg + m)),
            b: max(0.0, min(1.0, bv + m)),
            isDarkBg: lum < 0.50
        )
    }

    func mimicHexString(_ r: Double, _ g: Double, _ b: Double) -> String {
        func channel(_ value: Double) -> Int {
            max(0, min(255, Int((value * 255.0).rounded())))
        }
        return String(format: "#%02X%02X%02X", channel(r), channel(g), channel(b))
    }

    /// v0.5.1 核心算法：160×100 空间拟态场 + 背景文字避让
    /// - 局部平滑背景色 blurRGB（可分离盒式模糊半径 6）→ 每个位置专属拟态线色
    /// - Sobel 梯度幅值 → 半径 2 平滑归一化 → avoidAlpha（空白 ~1.0，背景文字/密集网格 ~0.35）
    /// - 输出预乘 RGBA PNG（data URL）+ CGImage + 平均线色 + 平均背景 HEX
    func buildMimicField(from bgImage: CGImage) -> (pngDataURL: String, fieldCGImage: CGImage, meanLineRGB: (Double, Double, Double), summaryHex: String)? {
        let W = 160
        let H = 100
        let count = W * H
        guard let sRGB = CGColorSpace(name: CGColorSpace.sRGB) else { return nil }

        // 1. 把背景帧缩绘进 160×100 32-bit RGBA 缓冲（翻转 CTM 使缓冲第 0 行 = 图像顶部）
        var src = [UInt8](repeating: 0, count: count * 4)
        var drew = false
        src.withUnsafeMutableBytes { raw in
            guard let base = raw.baseAddress,
                  let ctx = CGContext(
                    data: base,
                    width: W,
                    height: H,
                    bitsPerComponent: 8,
                    bytesPerRow: W * 4,
                    space: sRGB,
                    bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue
                  ) else { return }
            ctx.interpolationQuality = .medium
            ctx.translateBy(x: 0, y: CGFloat(H))
            ctx.scaleBy(x: 1, y: -1)
            ctx.draw(bgImage, in: CGRect(x: 0, y: 0, width: CGFloat(W), height: CGFloat(H)))
            drew = true
        }
        guard drew else { return nil }

        // 2. 解预乘为 0...1 浮点，并计算灰度
        var rD = [Double](repeating: 0, count: count)
        var gD = [Double](repeating: 0, count: count)
        var bD = [Double](repeating: 0, count: count)
        var gray = [Double](repeating: 0, count: count)
        for i in 0..<count {
            let o = i * 4
            let a = Double(src[o + 3]) / 255.0
            var r = Double(src[o]) / 255.0
            var g = Double(src[o + 1]) / 255.0
            var b = Double(src[o + 2]) / 255.0
            if a > 0.001 && a < 0.999 {
                r = min(1.0, r / a)
                g = min(1.0, g / a)
                b = min(1.0, b / a)
            } else if a <= 0.001 {
                r = 1.0; g = 1.0; b = 1.0
            }
            rD[i] = r; gD[i] = g; bD[i] = b
            gray[i] = 0.2126 * r + 0.7152 * g + 0.0722 * b
        }

        // 3. 可分离盒式模糊（半径 6）：水平 → 垂直
        let radius = 6
        var tmpR = [Double](repeating: 0, count: count)
        var tmpG = [Double](repeating: 0, count: count)
        var tmpB = [Double](repeating: 0, count: count)
        var blurR = [Double](repeating: 0, count: count)
        var blurG = [Double](repeating: 0, count: count)
        var blurB = [Double](repeating: 0, count: count)
        for y in 0..<H {
            let row = y * W
            for x in 0..<W {
                let x0 = max(0, x - radius)
                let x1 = min(W - 1, x + radius)
                var sR = 0.0, sG = 0.0, sB = 0.0
                for xx in x0...x1 {
                    let idx = row + xx
                    sR += rD[idx]; sG += gD[idx]; sB += bD[idx]
                }
                let inv = 1.0 / Double(x1 - x0 + 1)
                let o = row + x
                tmpR[o] = sR * inv; tmpG[o] = sG * inv; tmpB[o] = sB * inv
            }
        }
        for y in 0..<H {
            let y0 = max(0, y - radius)
            let y1 = min(H - 1, y + radius)
            let inv = 1.0 / Double(y1 - y0 + 1)
            for x in 0..<W {
                var sR = 0.0, sG = 0.0, sB = 0.0
                for yy in y0...y1 {
                    let idx = yy * W + x
                    sR += tmpR[idx]; sG += tmpG[idx]; sB += tmpB[idx]
                }
                let o = y * W + x
                blurR[o] = sR * inv; blurG[o] = sG * inv; blurB[o] = sB * inv
            }
        }

        // 4. 背景文字/边缘避让图：3×3 Sobel 梯度幅值 → 半径 2 均值平滑 → 归一化
        var mag = [Double](repeating: 0, count: count)
        for y in 0..<H {
            let ym = max(0, y - 1)
            let yp = min(H - 1, y + 1)
            let row = y * W
            for x in 0..<W {
                let xm = max(0, x - 1)
                let xp = min(W - 1, x + 1)
                let tl = gray[ym * W + xm], tc = gray[ym * W + x], tr = gray[ym * W + xp]
                let ml = gray[row + xm], mr = gray[row + xp]
                let bl = gray[yp * W + xm], bc = gray[yp * W + x], br = gray[yp * W + xp]
                let gx = (tr + 2.0 * mr + br) - (tl + 2.0 * ml + bl)
                let gy = (bl + 2.0 * bc + br) - (tl + 2.0 * tc + tr)
                mag[row + x] = abs(gx) + abs(gy)
            }
        }
        var smooth = [Double](repeating: 0, count: count)
        var maxSmooth = 0.0
        for y in 0..<H {
            let y0 = max(0, y - 2)
            let y1 = min(H - 1, y + 2)
            for x in 0..<W {
                let x0 = max(0, x - 2)
                let x1 = min(W - 1, x + 2)
                var sum = 0.0
                var n = 0
                for yy in y0...y1 {
                    let row = yy * W
                    for xx in x0...x1 {
                        sum += mag[row + xx]
                        n += 1
                    }
                }
                let v = n > 0 ? sum / Double(n) : 0.0
                smooth[y * W + x] = v
                if v > maxSmooth { maxSmooth = v }
            }
        }
        let denom = max(0.12, maxSmooth)

        // 5. 逐像素专属拟态线色 + 文字避让 Alpha（预乘写入输出缓冲）
        var out = [UInt8](repeating: 0, count: count * 4)
        var sumLineR = 0.0, sumLineG = 0.0, sumLineB = 0.0
        var sumBgR = 0.0, sumBgG = 0.0, sumBgB = 0.0
        for i in 0..<count {
            let line = mimicLineColorSRGB(r: blurR[i], g: blurG[i], b: blurB[i])
            let density = min(1.0, max(0.0, smooth[i] / denom))
            let avoidAlpha = max(0.35, 1.0 - min(1.0, density * 1.35) * 0.65)
            let o = i * 4
            let aByte = UInt8(max(0, min(255, Int((avoidAlpha * 255.0).rounded()))))
            out[o] = UInt8(max(0, min(255, Int((line.r * avoidAlpha * 255.0).rounded()))))
            out[o + 1] = UInt8(max(0, min(255, Int((line.g * avoidAlpha * 255.0).rounded()))))
            out[o + 2] = UInt8(max(0, min(255, Int((line.b * avoidAlpha * 255.0).rounded()))))
            out[o + 3] = aByte
            sumLineR += line.r; sumLineG += line.g; sumLineB += line.b
            sumBgR += rD[i]; sumBgG += gD[i]; sumBgB += bD[i]
        }
        let invCount = 1.0 / Double(count)
        let meanLineR = sumLineR * invCount
        let meanLineG = sumLineG * invCount
        let meanLineB = sumLineB * invCount
        let summaryHex = mimicHexString(sumBgR * invCount, sumBgG * invCount, sumBgB * invCount)

        guard let provider = CGDataProvider(data: Data(out) as CFData),
              let fieldImage = CGImage(
                width: W,
                height: H,
                bitsPerComponent: 8,
                bitsPerPixel: 32,
                bytesPerRow: W * 4,
                space: sRGB,
                bitmapInfo: CGBitmapInfo(rawValue: CGImageAlphaInfo.premultipliedLast.rawValue),
                provider: provider,
                decode: nil,
                shouldInterpolate: true,
                intent: .defaultIntent
              ) else { return nil }
        guard let pngData = NSBitmapImageRep(cgImage: fieldImage).representation(using: .png, properties: [:]) else { return nil }
        let dataURL = "data:image/png;base64," + pngData.base64EncodedString()
        return (
            pngDataURL: dataURL,
            fieldCGImage: fieldImage,
            meanLineRGB: (meanLineR, meanLineG, meanLineB),
            summaryHex: summaryHex
        )
    }

    /// 从持久化的 data URL 恢复空间拟态场 CGImage
    func decodeMimicFieldImage(from dataURL: String) -> CGImage? {
        guard let comma = dataURL.firstIndex(of: ",") else { return nil }
        let b64 = String(dataURL[dataURL.index(after: comma)...])
        guard let data = Data(base64Encoded: b64), !data.isEmpty else { return nil }
        guard let rep = NSBitmapImageRep(data: data) else { return nil }
        return rep.cgImage
    }

    func ghostLineRGB() -> (r: Double, g: Double, b: Double) {
        if lineMode == 3 && mimicHasSample {
            return (mimicLineR, mimicLineG, mimicLineB)
        }
        if lineMode == 1 { return (0.05, 0.05, 0.05) }
        if lineMode == 2 { return (0.95, 0.95, 0.95) }
        let dark = NSApp.effectiveAppearance.bestMatch(from: [.aqua, .darkAqua]) == .darkAqua
        return dark ? (0.95, 0.95, 0.95) : (0.05, 0.05, 0.05)
    }

    /// 当前空间拟态场 data URL：仅「线稿 + 拟态 + 已加载拟态场」时返回，否则空串（单色模式）
    func ghostFieldURL() -> String {
        guard lineMode == 3, mimicFieldCGImage != nil, !mimicCardFieldB64.isEmpty else { return "" }
        return mimicCardFieldB64
    }

    func ghostLineColor() -> Double {
        let rgb = ghostLineRGB()
        return 0.2126 * rgb.r + 0.7152 * rgb.g + 0.0722 * rgb.b
    }

    func ghostActive() -> Bool {
        guard displayMode != 0, !showingNotice else { return false }
        guard currentSource != nil else { return false }
        // 窗口隐藏时暂停本地 ghostTimer 与网页端魔术布视频轮询；selftest 离屏截图不受影响
        if !selftest, let w = window, !w.isVisible { return false }
        return true
    }

    func applyGhost() {
        let active = ghostActive()
        let mode = active ? displayMode : 0
        let rgb = ghostLineRGB()
        let rStr = String(format: "%.3f", rgb.r)
        let gStr = String(format: "%.3f", rgb.g)
        let bStr = String(format: "%.3f", rgb.b)
        let scene = sceneMode.rawValue
        let field = mode == 1 ? ghostFieldURL() : ""
        // 每个文档（含跨进程 iframe）各自套滤镜：主文档的 CSS filter 管不到跨进程 iframe 的内部，
        // 各帧的脚本会各自把自己的视频/画布单独处理，避免每帧重算整帧滤镜。
        // 本地视频播放时 webView 已隐藏并卸载为空页，不再向隐藏页面注入魔术布轮询。
        if !(webView?.isHidden ?? true) {
            applyGhostJS(mode: mode, r: rStr, g: gStr, b: bStr, scene: scene, field: field)
            for frame in ghostFrames where !frame.isMainFrame {
                applyGhostJS(mode: mode, r: rStr, g: gStr, b: bStr, scene: scene, field: field, frame: frame)
            }
            if case .novel = currentSource {
                applyNovelStyle()
            }
        }
        if let videoView = videoView {
            videoView.playerLayer.isHidden = active
            videoView.ghostLayer.isHidden = !active
            if !active { videoView.ghostLayer.contents = nil }
        }
        applySmartFocus()
        refreshGhostTimer()
    }

    /// 同步本地小说阅读器的深浅色/终端日志皮肤（与 novel.html 约定接口）
    func applyNovelStyle() {
        guard case .novel = currentSource else { return }
        let isDark = ghostLineColor() > 0.5
        let js = "window.__stealthNovelStyle && window.__stealthNovelStyle(\(isDark ? "true" : "false"), \(novelLogStyle ? "true" : "false"))"
        webView?.evaluateJavaScript(js, completionHandler: nil)
    }

    /// 页面是 SPA / iframe 套壳时，documentEnd 钩子常常等不到（长加载页面不会触发 didFinish），
    /// 所以脚本提前到 documentStart，并在文档未就绪时短暂重试，直到 __stealthGhost 真正生效。
    private func applyGhostJS(mode: Int, r: String, g: String, b: String, scene: Int, field: String = "", attempt: Int = 0, frame: WKFrameInfo? = nil) {
        // 注意 __stealthGhost(modeArg, rgbOrR, sceneArg, gArg, bArg, fieldUrlArg) 的参数顺序
        // field 为空串即单色模式；大字段用 jsonLiteral 安全转义，避免破坏 JS 字符串
        let js = "(function(){ if (!window.__stealthGhost) return false; window.__stealthGhost(\(mode), \(r), \(scene), \(g), \(b), \(jsonLiteral(field))); return true; })()"
        let handle: (Bool) -> Void = { [weak self] applied in
            guard let self = self else { return }
            let sceneNeedsCss = scene == 3 || scene == 4
            let needsApply = mode != 0 || sceneNeedsCss
            let activeNow = self.ghostActive() || (sceneNeedsCss && self.sceneMode.rawValue == scene)
            if needsApply, !applied, attempt < 8, activeNow, !(self.webView?.isHidden ?? false) {
                DispatchQueue.main.asyncAfter(deadline: .now() + 0.35) { [weak self] in
                    guard let self = self, self.displayMode == mode, self.sceneMode.rawValue == scene, !(self.webView?.isHidden ?? false) else { return }
                    let stillActive = self.ghostActive() || (sceneNeedsCss && self.sceneMode.rawValue == scene)
                    guard stillActive else { return }
                    self.applyGhostJS(mode: mode, r: r, g: g, b: b, scene: scene, field: field, attempt: attempt + 1, frame: frame)
                }
            }
        }
        if let frame = frame {
            webView?.evaluateJavaScript(js, in: frame, in: .page) { result in
                handle(((try? result.get()) as? Bool) == true)
            }
        } else {
            webView?.evaluateJavaScript(js) { result, _ in
                handle((result as? Bool) == true)
            }
        }
    }

    // MARK: WKScriptMessageHandler（主文档就绪后重套魔术布 / 本地小说通信）

    func userContentController(_ userContentController: WKUserContentController, didReceive message: WKScriptMessage) {
        if message.name == "novelProgress" {
            handleNovelMessage(message.body)
            return
        }
        if message.name == "smartFocus" {
            handleSmartFocusMessage(message.body, frame: message.frameInfo)
            return
        }
        guard message.name == "ghostFrame" else { return }
        let frame = message.frameInfo
        let key = (frame.isMainFrame ? "main" : "sub") + "|" + (frame.request.url?.absoluteString ?? "")
        if let idx = ghostFrames.firstIndex(where: { ($0.isMainFrame ? "main" : "sub") + "|" + ($0.request.url?.absoluteString ?? "") == key }) {
            ghostFrames[idx] = frame
        } else {
            ghostFrames.append(frame)
            if ghostFrames.count > 60 { ghostFrames.removeFirst(ghostFrames.count - 60) }
        }
        let mode = ghostActive() ? displayMode : 0
        let rgb = ghostLineRGB()
        let rStr = String(format: "%.3f", rgb.r)
        let gStr = String(format: "%.3f", rgb.g)
        let bStr = String(format: "%.3f", rgb.b)
        if webView?.isHidden != true {
            applyGhostJS(mode: mode, r: rStr, g: gStr, b: bStr, scene: sceneMode.rawValue, field: mode == 1 ? ghostFieldURL() : "", frame: frame)
            applySmartFocusJS(frame: frame, attempt: 0)
        }
        applyMuted()
    }

    func displayModeTitle(_ mode: Int) -> String {
        switch mode {
        case 1: return L("线稿", "Sketch")
        case 2: return L("灰度隐身", "Gray Stealth")
        default: return L("原色", "Original Color")
        }
    }

    func setDisplayMode(_ mode: Int, announce: Bool = true) {
        if loginModeActive { leaveInteractiveForManualAdjust() }
        let clamped = max(0, min(2, mode))
        displayMode = clamped
        applyGhost()
        updateStatusIcon()
        saveState()
        updateMenuStates()
        if announce { flash(L("魔术布：", "Magic Cloth: ") + displayModeTitle(clamped)) }
    }

    /// ⌥G：线稿(1) → 灰度隐身(2) → 原色(0) → 线稿(1)
    func cycleDisplayMode(announce: Bool = true) {
        let next: Int
        switch displayMode {
        case 1: next = 2
        case 2: next = 0
        default: next = 1
        }
        setDisplayMode(next, announce: announce)
    }

    func toggleGhost() {
        if case .novel = currentSource {
            novelLogStyle.toggle()
            if !selftest { defaults.set(novelLogStyle, forKey: "novelLogStyle") }
            applyNovelStyle()
            saveState()
            updateMenuStates()
            flash(novelLogStyle ? L("小说皮肤：终端日志", "Novel Skin: Terminal Log") : L("小说皮肤：纯净文字", "Novel Skin: Clean Text"))
            return
        }
        cycleDisplayMode()
    }

    /// ⌥⇧B / 菜单「登录模式」：需要扫码看原色二维码时临时切到原色不透明+可点击，再按还原
    func toggleLoginMode() {
        if !loginModeActive {
            // 如果当前已经是「原色 + 可点击 + 不透明」（例如手动改过，或从旧版本/默认值启动），
            // 这个状态不能当作“摸鱼原状态”存下来，否则退出登录模式时还是原样、看起来像没恢复。
            let alreadyLoginState = displayMode == 0 && !clickThrough && opacity >= 0.999
            loginSavedDisplayMode = alreadyLoginState ? kDefaultDisplayMode : displayMode
            loginSavedClickThrough = true
            loginSavedOpacity = alreadyLoginState ? kDefaultOpacity : opacity
            loginModeActive = true
            clickThrough = false
            displayMode = 0
            opacity = 1.0
            applyGhost()
            applyClickThrough()
            applyAlpha()
            NSApp.activate(ignoringOtherApps: true)
            window.makeKeyAndOrderFront(nil)
            saveState()
            updateStatusIcon()
            updateMenuStates()
            positionEdgeDock()
            syncEdgeDockVisibility()
            refreshEdgeDock()
            flash(L("登录模式：原色 + 可点击", "Login Mode: Full Color"))
        } else {
            loginModeActive = false
            displayMode = loginSavedDisplayMode
            opacity = loginSavedOpacity
            clickThrough = true
            applyGhost()
            applyClickThrough()
            applyAlpha()
            saveState()
            updateStatusIcon()
            updateMenuStates()
            positionEdgeDock()
            syncEdgeDockVisibility()
            refreshEdgeDock()
            flash(L("已恢复摸鱼", "Back to Stealth"))
        }
    }

    func toggleInteractiveMode() { toggleClickThrough() }

    func setLineMode(_ mode: Int) {
        lineMode = max(0, min(3, mode))
        applyGhost()
        saveState()
        updateMenuStates()
        flash([L("自动", "Auto"), L("深色线条", "Dark Lines"), L("浅色线条", "Light Lines"), L("拟态", "Mimic")][lineMode])
    }

    /// 零权限一次采集拟态吸管：用 AppKit 原生 NSColorSampler 采集背景色，
    /// 采样瞬间短暂隐藏自身窗口与小点栏，避免吸到播放器自己的线稿。
    func sampleMimicBackground() {
        let wasVisible = window?.isVisible ?? false
        if wasVisible {
            window?.orderOut(nil)
            edgeDockPanel?.orderOut(nil)
        }
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.08) { [weak self] in
            NSColorSampler().show { [weak self] picked in
                DispatchQueue.main.async {
                    guard let self = self else { return }
                    let restoreWindow = {
                        if wasVisible {
                            self.window?.orderFrontRegardless()
                            self.syncEdgeDockVisibility()
                        }
                    }
                    guard let picked = picked else {
                        // 用户按 Esc 取消：恢复显示，不改任何状态
                        restoreWindow()
                        return
                    }
                    let res = self.computeMimicLineRGB(from: picked)
                    self.mimicLineR = res.r
                    self.mimicLineG = res.g
                    self.mimicLineB = res.b
                    self.mimicBgHex = res.bgHex
                    self.mimicHasSample = true
                    self.lineMode = 3
                    // 单点吸管 = 单色拟态：清空空间拟态场
                    self.mimicCardFieldB64 = ""
                    self.mimicFieldCGImage = nil
                    if !self.selftest {
                        self.defaults.removeObject(forKey: "mimicCardFieldB64")
                    }
                    if self.loginModeActive {
                        self.exitInteractiveModeSilently()
                    }
                    self.displayMode = 1
                    restoreWindow()
                    self.applyGhost()
                    self.saveState()
                    self.rebuildStatusMenu()
                    self.updateStatusIcon()
                    self.updateMenuStates()
                    self.refreshEdgeDock()
                    self.flash(self.L("拟态已提取 \(res.bgHex)", "Camouflage: \(res.bgHex)"))
                }
            }
        }
    }

    /// ⌥C / 侧边拟态小圆点 / 菜单入口：第一次弹出幽默双语提示（带「不再提醒」），
    /// 确认后自动截取窗口背后同尺寸卡片并做空间逐区拟态。
    func triggerCardMimicCapture() {
        let suppressKey = "suppressMimicCaptureNotice"
        let suppressed = defaults.bool(forKey: suppressKey)
        if !suppressed && !selftest {
            let alert = NSAlert()
            alert.messageText = L("准备「偷瞄」一眼背后的桌布？", "Take a quick 1-frame peek behind the window?")
            alert.informativeText = L(
                "背景卡片拟态会拍下你窗口正后面的 1 帧画面（比如左黑右白的 IDE 和 Excel），算出哪里该用深线、哪里该用浅线，并在文字上方自动淡化避让。\n\n• 仅点击时拍 1 帧，拍完就放手——平时 0 后台录屏、0 联网上传\n• 苹果规定哪怕只拍 1 帧也要点一次系统「屏幕录制」授权，不是我要偷看你摸鱼\n• 不想给权限？点「只用单点吸管」照样 0 权限玩拟态",
                "Card Mimicry captures one static frame directly behind LazyScout (like your split dark IDE and white Excel sheet) so lines adapt per region and gently fade over your real text.\n\n• One frame on click only — zero background recording, zero uploads\n• macOS requires Screen Recording permission even for a single snapshot (Apple's rule, not us spying)\n• Prefer zero permissions? Switch to the 1-Click Eyedropper instead."
            )
            alert.alertStyle = .informational
            alert.showsSuppressionButton = true
            alert.addButton(withTitle: L("拍背景拟态", "Capture Background Card"))
            alert.addButton(withTitle: L("只用单点吸管（0 权限）", "Eyedropper Only (0 Permissions)"))
            alert.addButton(withTitle: L("取消", "Cancel"))
            alert.suppressionButton?.title = L("不再提醒", "Don't show again")
            NSApp.activate(ignoringOtherApps: true)
            let response = alert.runModal()
            if alert.suppressionButton?.state == .on {
                defaults.set(true, forKey: suppressKey)
            }
            switch response {
            case .alertFirstButtonReturn:
                captureBackgroundCardAndApplyMimic()
            case .alertSecondButtonReturn:
                sampleMimicBackground()
            default:
                return
            }
            return
        }
        captureBackgroundCardAndApplyMimic()
    }

    /// 自动截取窗口正背后同尺寸 1 帧画面（ScreenCaptureKit，macOS 14+），
    /// 通过 excludingApplications 自动排除 LazyScout 自己，连窗口闪烁都省了。
    func captureBackgroundCardAndApplyMimic() {
        if !CGPreflightScreenCaptureAccess() {
            _ = CGRequestScreenCaptureAccess()
            flash(L(
                "请在系统设置 → 隐私与安全性 → 屏幕录制 勾选 LazyScout 后再点一次",
                "Enable Screen Recording for LazyScout in System Settings, then click again"
            ))
            return
        }
        guard let window = window else { return }
        let targetFrame = window.frame

        // 按交集面积最大匹配窗口所在 NSScreen
        var matchedScreen: NSScreen?
        var bestArea: CGFloat = 0
        for screen in NSScreen.screens {
            let inter = screen.frame.intersection(targetFrame)
            let area = inter.isNull ? 0 : inter.width * inter.height
            if area > bestArea {
                bestArea = area
                matchedScreen = screen
            }
        }
        if matchedScreen == nil {
            let center = NSPoint(x: targetFrame.midX, y: targetFrame.midY)
            matchedScreen = NSScreen.screens.first(where: { NSMouseInRect(center, $0.frame, false) })
                ?? NSScreen.main
                ?? NSScreen.screens.first
        }
        guard let screen = matchedScreen else {
            flash(L("未找到所在屏幕，请稍后重试", "No display found — please try again"))
            return
        }
        let screenFrame = screen.frame
        var displayID: CGDirectDisplayID = CGMainDisplayID()
        if let screenNumber = screen.deviceDescription[NSDeviceDescriptionKey("NSScreenNumber")] as? CGDirectDisplayID {
            displayID = screenNumber
        } else if let number = screen.deviceDescription[NSDeviceDescriptionKey("NSScreenNumber")] as? NSNumber {
            displayID = CGDirectDisplayID(number.uint32Value)
        }
        let selfPID = ProcessInfo.processInfo.processIdentifier

        Task { [weak self] in
            do {
                let content = try await SCShareableContent.excludingDesktopWindows(false, onScreenWindowsOnly: true)
                guard let scDisplay = content.displays.first(where: { $0.displayID == displayID }) ?? content.displays.first else {
                    DispatchQueue.main.async { [weak self] in
                        guard let self = self else { return }
                        self.flash(self.L("未找到可截取的显示器，请改用单点吸管", "No capturable display found — try the eyedropper"))
                    }
                    return
                }
                let selfApps = content.applications.filter { $0.processID == selfPID }
                let filter = SCContentFilter(display: scDisplay, excludingApplications: selfApps, exceptingWindows: [])

                // AppKit 原点在左下，SCDisplay 原点在左上：精确换算相对该屏幕左上角的 sourceRect
                let dispW = CGFloat(scDisplay.width)
                let dispH = CGFloat(scDisplay.height)
                let relX = max(0, min(dispW - 2, targetFrame.minX - screenFrame.minX))
                let relY = max(0, min(dispH - 2, screenFrame.maxY - targetFrame.maxY))
                let relW = max(2, min(dispW - relX, targetFrame.width))
                let relH = max(2, min(dispH - relY, targetFrame.height))

                let cfg = SCStreamConfiguration()
                cfg.sourceRect = CGRect(x: relX, y: relY, width: relW, height: relH)
                cfg.width = min(320, max(64, Int(relW.rounded())))
                cfg.height = min(320, max(64, Int(relH.rounded())))
                cfg.showsCursor = false
                cfg.scalesToFit = true

                let cgImage = try await SCScreenshotManager.captureImage(contentFilter: filter, configuration: cfg)
                DispatchQueue.main.async { [weak self] in
                    self?.applyMimicCard(from: cgImage)
                }
            } catch {
                log("card capture failed: \(error.localizedDescription)")
                DispatchQueue.main.async { [weak self] in
                    guard let self = self else { return }
                    self.flash(self.L(
                        "背景卡片截取失败：请检查录屏权限，或改用「单点吸管拟态」",
                        "Card capture failed — check Screen Recording permission or use the Eyedropper"
                    ))
                }
            }
        }
    }

    /// 应用截取到的背后卡片：生成空间拟态场并切到线稿拟态
    func applyMimicCard(from cgImage: CGImage) {
        guard let built = buildMimicField(from: cgImage) else {
            flash(L("背景卡片解析失败，请改用单点吸管", "Could not analyze the card — try the Eyedropper"))
            return
        }
        mimicCardFieldB64 = built.pngDataURL
        mimicFieldCGImage = built.fieldCGImage
        mimicLineR = built.meanLineRGB.0
        mimicLineG = built.meanLineRGB.1
        mimicLineB = built.meanLineRGB.2
        mimicBgHex = built.summaryHex
        mimicHasSample = true
        lineMode = 3
        if loginModeActive {
            exitInteractiveModeSilently()
        }
        displayMode = 1
        applyGhost()
        saveState()
        rebuildStatusMenu()
        updateStatusIcon()
        updateMenuStates()
        refreshEdgeDock()
        flash(L("已按背后卡片拟态", "Card Camouflage Applied"))
    }

    func refreshGhostTimer() {
        if ghostActive(), case .video = currentSource, player != nil {
            if ghostTimer == nil {
                let timer = Timer(timeInterval: 1.0 / 60.0, repeats: true) { [weak self] _ in
                    self?.renderGhostFrame()
                }
                RunLoop.main.add(timer, forMode: .common)
                ghostTimer = timer
            }
        } else {
            ghostTimer?.invalidate()
            ghostTimer = nil
        }
    }

    func renderGhostFrame() {
        guard ghostActive(), case .video = currentSource, let output = videoOutput, player != nil else { return }
        let itemTime = output.itemTime(forHostTime: CACurrentMediaTime())
        guard output.hasNewPixelBuffer(forItemTime: itemTime) else { return }
        guard let buffer = output.copyPixelBuffer(forItemTime: itemTime, itemTimeForDisplay: nil) else { return }
        var image = CIImage(cvPixelBuffer: buffer)
        let transform = videoPreferredTransform
        if !transform.isIdentity {
            image = image.transformed(by: transform)
            let extent = image.extent
            image = image.transformed(by: CGAffineTransform(translationX: -extent.minX, y: -extent.minY))
        }
        let extent = image.extent
        let maxSide: CGFloat = 900
        let longest = max(extent.width, extent.height)
        if longest > maxSide {
            let scale = maxSide / longest
            image = image.transformed(by: CGAffineTransform(scaleX: scale, y: scale))
        }
        let outputImage: CIImage
        if displayMode == 2 {
            // 灰度隐身：CIColorControls 柔和灰度帧（复用已验证稳定的 ghostLayer 链路，避免 playerLayer.filters 黑屏）
            guard let grayFilter = CIFilter(name: "CIColorControls") else { return }
            grayFilter.setValue(image, forKey: kCIInputImageKey)
            grayFilter.setValue(0.0, forKey: "inputSaturation")
            grayFilter.setValue(0.85, forKey: "inputContrast")
            guard let grayImage = grayFilter.outputImage else { return }
            outputImage = grayImage.cropped(to: grayImage.extent)
        } else {
            guard let filter = CIFilter(name: "CILineOverlay") else { return }
            filter.setValue(image, forKey: kCIInputImageKey)
            filter.setValue(0.07, forKey: "inputNRNoiseLevel")
            filter.setValue(0.7, forKey: "inputNRSharpness")
            filter.setValue(1.2, forKey: "inputEdgeIntensity")
            filter.setValue(0.1, forKey: "inputThreshold")
            filter.setValue(50.0, forKey: "inputContrast")
            guard let lineImage = filter.outputImage else { return }
            if displayMode == 1, lineMode == 3, let fieldCG = mimicFieldCGImage {
                // 空间拟态：CILineOverlay 得到透明底边缘遮罩（Alpha 即边缘强度），
                // 把 160×100 拟态场等比拉伸对齐到视频帧范围，再用 CISourceInCompositing 纯 GPU 合成。
                let extent = lineImage.extent
                let edgeImg = lineImage.cropped(to: extent)
                let fieldImg = CIImage(cgImage: fieldCG)
                let fw = max(1.0, fieldImg.extent.width)
                let fh = max(1.0, fieldImg.extent.height)
                // Core Image 为 Y 向上坐标系：CIImage(cgImage:) 与 CILineOverlay 同向，仅缩放+平移，不翻转 Y
                let align = CGAffineTransform(scaleX: extent.width / fw, y: extent.height / fh)
                    .concatenating(CGAffineTransform(translationX: extent.minX, y: extent.minY))
                let scaledField = fieldImg.transformed(by: align)
                guard let compose = CIFilter(name: "CISourceInCompositing") else { return }
                compose.setValue(scaledField, forKey: kCIInputImageKey)
                compose.setValue(edgeImg, forKey: kCIInputBackgroundImageKey)
                guard let composed = compose.outputImage else { return }
                outputImage = composed.cropped(to: extent)
            } else {
                let rgb = ghostLineRGB()
                let recolor = CIFilter(name: "CIColorMatrix")
                recolor?.setValue(lineImage, forKey: kCIInputImageKey)
                recolor?.setValue(CIVector(x: 0, y: 0, z: 0, w: 0), forKey: "inputRVector")
                recolor?.setValue(CIVector(x: 0, y: 0, z: 0, w: 0), forKey: "inputGVector")
                recolor?.setValue(CIVector(x: 0, y: 0, z: 0, w: 0), forKey: "inputBVector")
                recolor?.setValue(CIVector(x: 0, y: 0, z: 0, w: 1), forKey: "inputAVector")
                // 保持原始 Alpha（透明背景不变），仅把可见线条染成拟态/灰度三通道色
                recolor?.setValue(CIVector(x: CGFloat(rgb.r), y: CGFloat(rgb.g), z: CGFloat(rgb.b), w: 0), forKey: "inputBiasVector")
                let recolored = recolor?.outputImage ?? lineImage
                outputImage = recolored.cropped(to: recolored.extent)
            }
        }
        if let cg = ghostContext.createCGImage(outputImage, from: outputImage.extent) {
            videoView?.ghostLayer.contents = cg
        }
    }

    // MARK: 状态栏

    func setupStatusItem() {
        let item = NSStatusBar.system.statusItem(withLength: NSStatusItem.variableLength)
        item.button?.imagePosition = .imageLeading
        item.button?.toolTip = L("摸鱼播放器", "LazyScout")
        statusItem = item
        rebuildStatusMenu()
    }

    func rebuildStatusMenu() {
        let menu = NSMenu()
        menu.delegate = self

        sceneModeItems = []
        newsRefreshItems = []
        displayModeItems = []
        lineModeItems = []
        opacityMenuItems = []
        languageItems = []
        marksMenuItems = []
        marksRootItem = nil
        addMarkMenuItem = nil
        clearAllMarksItem = nil
        clearCookiesItem = nil
        mimicMenuItem = nil
        mimicLineModeItem = nil
        cardMimicMenuItem = nil

        let visibility = NSMenuItem(title: L("隐藏窗口　⌥H", "Hide Window　⌥H"), action: #selector(actionToggleVisibility), keyEquivalent: "")
        visibility.target = self
        menu.addItem(visibility)
        visibilityItem = visibility

        let interactive = NSMenuItem(title: L("摸鱼操作：保持伪装可点击（⌥T）", "Stealth Operate: Clickable (⌥T)"), action: #selector(actionToggleInteractiveMode), keyEquivalent: "")
        interactive.target = self
        menu.addItem(interactive)
        interactiveModeItem = interactive

        let loginEntry = NSMenuItem(title: L("登录模式：原色可点击（⌥⇧B）", "Login Mode: Full Color (⌥⇧B)"), action: #selector(actionToggleLoginMode), keyEquivalent: "")
        loginEntry.target = self
        menu.addItem(loginEntry)
        loginModeItem = loginEntry

        let edgeSide = NSMenuItem(title: L("侧边小点：右侧 / 左侧", "Edge Dots: Right / Left"), action: #selector(actionToggleEdgeDockSide), keyEquivalent: "")
        edgeSide.target = self
        menu.addItem(edgeSide)
        edgeDockSideItem = edgeSide

        let mute = NSMenuItem(title: L("静音", "Mute"), action: #selector(actionToggleMute), keyEquivalent: "")
        mute.target = self
        menu.addItem(mute)
        muteItem = mute

        let sceneRoot = NSMenuItem(title: L("场景模式", "Scene Mode"), action: nil, keyEquivalent: "")
        let sceneMenu = NSMenu(title: L("场景模式", "Scene Mode"))
        let sceneTitles: [(SceneMode, String)] = [
            (.shortVideo, L("短视频模式　⌥1", "Short Video Mode　⌥1")),
            (.video, L("视频模式　⌥2", "Video Mode　⌥2")),
            (.novel, L("小说模式　⌥3", "Novel Mode　⌥3")),
            (.news, L("新闻模式　⌥4", "News Mode　⌥4"))
        ]
        for (mode, title) in sceneTitles {
            let entry = NSMenuItem(title: title, action: #selector(actionSetSceneMode(_:)), keyEquivalent: "")
            entry.target = self
            entry.tag = mode.rawValue
            sceneMenu.addItem(entry)
            sceneModeItems.append(entry)
        }
        sceneRoot.submenu = sceneMenu
        menu.addItem(sceneRoot)

        let smartFocusEntry = NSMenuItem(title: L("智能聚焦（提取视频/正文）　⌥F", "Smart Focus (Extract Video/Article)　⌥F"), action: #selector(actionToggleSmartFocus), keyEquivalent: "")
        smartFocusEntry.target = self
        menu.addItem(smartFocusEntry)
        smartFocusItem = smartFocusEntry

        let autoFitEntry = NSMenuItem(title: L("自动贴合画面比例", "Auto-Fit Aspect Ratio"), action: #selector(actionToggleAutoFitAspect), keyEquivalent: "")
        autoFitEntry.target = self
        menu.addItem(autoFitEntry)
        autoFitAspectItem = autoFitEntry

        let newsRoot = NSMenuItem(title: L("新闻定时刷新", "News Auto-Refresh"), action: nil, keyEquivalent: "")
        let newsMenu = NSMenu(title: L("新闻定时刷新", "News Auto-Refresh"))
        let newsOptions: [(Int, String)] = [
            (0, L("关闭", "Off")),
            (60, L("每 1 分钟", "Every 1 min")),
            (180, L("每 3 分钟", "Every 3 min")),
            (300, L("每 5 分钟", "Every 5 min"))
        ]
        for (seconds, title) in newsOptions {
            let entry = NSMenuItem(title: title, action: #selector(actionSetNewsRefreshInterval(_:)), keyEquivalent: "")
            entry.target = self
            entry.tag = seconds
            newsMenu.addItem(entry)
            newsRefreshItems.append(entry)
        }
        newsRoot.submenu = newsMenu
        menu.addItem(newsRoot)

        let displayRoot = NSMenuItem(title: L("显示模式（⌥G 切换）", "Display Mode (⌥G to cycle)"), action: nil, keyEquivalent: "")
        let displayMenu = NSMenu(title: L("显示模式", "Display Mode"))
        for (idx, title) in [L("原色", "Original Color"), L("线稿", "Sketch"), L("灰度隐身", "Gray Stealth")].enumerated() {
            let entry = NSMenuItem(title: title, action: #selector(actionSetDisplayMode(_:)), keyEquivalent: "")
            entry.target = self
            entry.tag = idx
            displayMenu.addItem(entry)
            displayModeItems.append(entry)
        }
        displayRoot.submenu = displayMenu
        menu.addItem(displayRoot)

        let screenShareItem = NSMenuItem(title: L("防投屏/防录屏隐身", "Hide from Screen Share/Recording"), action: #selector(actionToggleScreenShareProtection), keyEquivalent: "")
        screenShareItem.target = self
        menu.addItem(screenShareItem)
        hideFromScreenShareItem = screenShareItem

        let playPauseItem = NSMenuItem(title: L("播放/暂停　⌥Space", "Play/Pause　⌥Space"), action: #selector(actionTogglePlayPause), keyEquivalent: "")
        playPauseItem.target = self
        menu.addItem(playPauseItem)
        let nextItem = NSMenuItem(title: L("下一条 / 快进 10s　⌥↓", "Next / Forward 10s　⌥↓"), action: #selector(actionNextItem), keyEquivalent: "")
        nextItem.target = self
        menu.addItem(nextItem)
        let prevItem = NSMenuItem(title: L("上一条 / 快退 10s　⌥↑", "Prev / Rewind 10s　⌥↑"), action: #selector(actionPrevItem), keyEquivalent: "")
        prevItem.target = self
        menu.addItem(prevItem)

        let lineRoot = NSMenuItem(title: L("线稿颜色", "Sketch Line Color"), action: nil, keyEquivalent: "")
        let lineMenu = NSMenu(title: L("线稿颜色", "Sketch Line Color"))
        let cardCaptureEntry = NSMenuItem(title: L("截取背后卡片拟态（⌥C）", "Capture Background Card (⌥C)"), action: #selector(actionCaptureBackgroundCardMimic), keyEquivalent: "")
        cardCaptureEntry.target = self
        lineMenu.addItem(cardCaptureEntry)
        cardMimicMenuItem = cardCaptureEntry
        mimicMenuItem = cardCaptureEntry
        let sampleMimicEntry = NSMenuItem(title: L("单点吸管拟态（0 权限）", "Eyedropper Mimic (0 Permissions)"), action: #selector(actionSampleMimicBackground), keyEquivalent: "")
        sampleMimicEntry.target = self
        lineMenu.addItem(sampleMimicEntry)
        lineMenu.addItem(.separator())
        for (idx, title) in [L("自动", "Auto"), L("深色线条", "Dark Lines"), L("浅色线条", "Light Lines")].enumerated() {
            let entry = NSMenuItem(title: title, action: #selector(actionSetLineMode(_:)), keyEquivalent: "")
            entry.target = self
            entry.tag = idx
            lineMenu.addItem(entry)
            lineModeItems.append(entry)
        }
        if mimicHasSample {
            let mimicEntry = NSMenuItem(title: L("当前拟态配色（\(mimicBgHex)）", "Current Mimic Color (\(mimicBgHex))"), action: #selector(actionSetLineMode(_:)), keyEquivalent: "")
            mimicEntry.target = self
            mimicEntry.tag = 3
            lineMenu.addItem(mimicEntry)
            lineModeItems.append(mimicEntry)
            mimicLineModeItem = mimicEntry
        }
        lineRoot.submenu = lineMenu
        menu.addItem(lineRoot)

        menu.addItem(.separator())

        let up = NSMenuItem(title: L("更不透明　⌥=", "More Opaque　⌥="), action: #selector(actionOpacityUp), keyEquivalent: "")
        up.target = self
        menu.addItem(up)
        let down = NSMenuItem(title: L("更透明　⌥-", "More Transparent　⌥-"), action: #selector(actionOpacityDown), keyEquivalent: "")
        down.target = self
        menu.addItem(down)

        let opacityRoot = NSMenuItem(title: L("透明度", "Opacity"), action: nil, keyEquivalent: "")
        let opacityMenu = NSMenu(title: L("透明度", "Opacity"))
        for percent in [10, 15, 20, 25, 30, 40, 50, 70, 100] {
            let entry = NSMenuItem(title: "\(percent)%", action: #selector(actionSetOpacityPercent(_:)), keyEquivalent: "")
            entry.target = self
            entry.tag = percent
            opacityMenu.addItem(entry)
            opacityMenuItems.append(entry)
        }
        opacityRoot.submenu = opacityMenu
        menu.addItem(opacityRoot)

        menu.addItem(.separator())

        let loadClipboardItem = NSMenuItem(title: L("打开剪贴板里的链接　⌥L", "Open Link from Clipboard　⌥L"), action: #selector(actionLoadClipboard), keyEquivalent: "")
        loadClipboardItem.target = self
        menu.addItem(loadClipboardItem)

        let openLinkItem = NSMenuItem(title: L("打开链接…", "Open Link…"), action: #selector(actionOpenLinkPrompt), keyEquivalent: "")
        openLinkItem.target = self
        menu.addItem(openLinkItem)

        let openVideoItem = NSMenuItem(title: L("打开本地视频…", "Open Local Video…"), action: #selector(actionOpenLocalVideo), keyEquivalent: "")
        openVideoItem.target = self
        menu.addItem(openVideoItem)

        let openNovelItem = NSMenuItem(title: L("打开本地小说 (.txt)…", "Open Local Novel (.txt)…"), action: #selector(actionOpenLocalNovel), keyEquivalent: "")
        openNovelItem.target = self
        menu.addItem(openNovelItem)

        // 收藏站点 / Marks 子菜单
        let marksRoot = NSMenuItem(title: L("收藏站点", "Marks"), action: nil, keyEquivalent: "")
        let marksMenu = NSMenu(title: L("收藏站点", "Marks"))
        let addMarkItem = NSMenuItem(title: L("收藏当前页面", "Mark Current Page"), action: #selector(actionAddCurrentMark), keyEquivalent: "")
        addMarkItem.target = self
        marksMenu.addItem(addMarkItem)
        addMarkMenuItem = addMarkItem
        marksMenu.addItem(.separator())
        let activeMarkTarget = currentMarkTarget()
        for mark in savedMarks {
            let entry = NSMenuItem(title: "\(mark.badge)  \(mark.title)", action: #selector(actionOpenSavedMark(_:)), keyEquivalent: "")
            entry.target = self
            entry.representedObject = mark.target
            entry.state = mark.target == activeMarkTarget ? .on : .off
            marksMenu.addItem(entry)
            marksMenuItems.append(entry)
        }
        if !savedMarks.isEmpty {
            marksMenu.addItem(.separator())
            let clearMarksItem = NSMenuItem(title: L("清空全部收藏", "Clear All Marks"), action: #selector(actionClearAllMarks), keyEquivalent: "")
            clearMarksItem.target = self
            marksMenu.addItem(clearMarksItem)
            clearAllMarksItem = clearMarksItem
        }
        marksRoot.submenu = marksMenu
        menu.addItem(marksRoot)
        marksRootItem = marksRoot

        menu.addItem(.separator())

        let reloadItem = NSMenuItem(title: L("重新加载", "Reload"), action: #selector(actionReload), keyEquivalent: "")
        reloadItem.target = self
        menu.addItem(reloadItem)

        let resetFrameItem = NSMenuItem(title: L("恢复默认窗口大小", "Reset Window Size"), action: #selector(actionResetFrame), keyEquivalent: "")
        resetFrameItem.target = self
        menu.addItem(resetFrameItem)

        let homeItem = NSMenuItem(title: L("回到首页", "Back to Home"), action: #selector(actionGoHome), keyEquivalent: "")
        homeItem.target = self
        menu.addItem(homeItem)

        let clearCookiesMenuItem = NSMenuItem(title: L("清除网站登录态与缓存", "Clear Cookies & Cache"), action: #selector(actionClearCookiesCache), keyEquivalent: "")
        clearCookiesMenuItem.target = self
        menu.addItem(clearCookiesMenuItem)
        self.clearCookiesItem = clearCookiesMenuItem

        menu.addItem(.separator())

        let languageRoot = NSMenuItem(title: L("语言", "Language"), action: nil, keyEquivalent: "")
        let languageMenu = NSMenu(title: L("语言", "Language"))
        let languageOptions: [(Int, String)] = [
            (0, L("跟随系统", "System Default")),
            (1, "中文"),
            (2, "English")
        ]
        for (modeValue, title) in languageOptions {
            let entry = NSMenuItem(title: title, action: #selector(actionSetLanguage(_:)), keyEquivalent: "")
            entry.target = self
            entry.tag = modeValue
            languageMenu.addItem(entry)
            languageItems.append(entry)
        }
        languageRoot.submenu = languageMenu
        menu.addItem(languageRoot)

        menu.addItem(.separator())

        let quitItem = NSMenuItem(title: L("退出摸鱼播放器", "Quit LazyScout"), action: #selector(actionQuit), keyEquivalent: "")
        quitItem.target = self
        menu.addItem(quitItem)

        statusItem?.menu = menu
        statusMenu = menu
        updateStatusIcon()
        updateMenuStates()
    }

    func updateStatusIcon() {
        guard let button = statusItem?.button else { return }
        let active = interactiveActive
        let name = active ? "play.rectangle.fill" : "play.rectangle"
        if let image = NSImage(systemSymbolName: name, accessibilityDescription: L("摸鱼播放器", "LazyScout")) {
            image.isTemplate = true
            button.image = image
        }
        button.toolTip = active
            ? L("摸鱼播放器 · 操作态（⌥T 回归摸鱼）", "LazyScout · Interactive (⌥T for stealth)")
            : L("摸鱼播放器 · 摸鱼态穿透中（⌥T 进入操作态）", "LazyScout · Stealth click-through (⌥T to interact)")
    }

    func updateMenuStates() {
        visibilityItem?.title = (window?.isVisible ?? false) ? L("隐藏窗口　⌥H", "Hide Window　⌥H") : L("显示窗口　⌥H", "Show Window　⌥H")
        interactiveModeItem?.state = (!clickThrough && !loginModeActive) ? .on : .off
        interactiveModeItem?.title = (!clickThrough && !loginModeActive)
            ? L("恢复穿透摸鱼（⌥T）", "Back to Click-through (⌥T)")
            : L("摸鱼操作：保持伪装可点击（⌥T）", "Stealth Operate: Clickable (⌥T)")
        loginModeItem?.state = loginModeActive ? .on : .off
        loginModeItem?.title = loginModeActive
            ? L("退出登录模式（⌥⇧B）", "Exit Login Mode (⌥⇧B)")
            : L("登录模式：原色可点击（⌥⇧B）", "Login Mode: Full Color (⌥⇧B)")
        edgeDockSideItem?.title = L("侧边小点：右侧 / 左侧", "Edge Dots: Right / Left")
        muteItem?.state = muted ? .on : .off
        muteItem?.title = muted ? L("静音（⌥M）", "Muted (⌥M)") : L("有声音（⌥M）", "Sound On (⌥M)")
        for item in displayModeItems { item.state = item.tag == displayMode ? .on : .off }
        for item in sceneModeItems { item.state = item.tag == sceneMode.rawValue ? .on : .off }
        for item in newsRefreshItems { item.state = item.tag == newsRefreshInterval ? .on : .off }
        hideFromScreenShareItem?.state = hideFromScreenShare ? .on : .off
        hideFromScreenShareItem?.title = hideFromScreenShare ? L("防投屏/防录屏隐身（已开启）", "Hide from Screen Share/Recording (On)") : L("防投屏/防录屏隐身（已关闭）", "Hide from Screen Share/Recording (Off)")
        for item in lineModeItems { item.state = item.tag == lineMode ? .on : .off }
        mimicLineModeItem?.title = L("当前拟态配色（\(mimicBgHex)）", "Current Mimic Color (\(mimicBgHex))")
        smartFocusItem?.state = smartFocus ? .on : .off
        autoFitAspectItem?.state = autoFitAspect ? .on : .off
        for item in languageItems { item.state = item.tag == languageMode ? .on : .off }
        let activeMarkTarget = currentMarkTarget()
        for item in marksMenuItems {
            item.state = ((item.representedObject as? String) == activeMarkTarget) ? .on : .off
        }
        let percent = Int((opacity * 100).rounded())
        for item in opacityMenuItems {
            item.state = item.tag == percent ? .on : .off
        }
        refreshEdgeDock()
    }

    func flash(_ text: String) {
        showHUD(text)
        guard let button = statusItem?.button else { return }
        flashWorkItem?.cancel()
        button.title = " " + text
        let item = DispatchWorkItem { [weak self] in
            self?.statusItem?.button?.title = ""
        }
        flashWorkItem = item
        DispatchQueue.main.asyncAfter(deadline: .now() + 1.4, execute: item)
    }

    func menuNeedsUpdate(_ menu: NSMenu) {
        updateMenuStates()
    }

    // MARK: 全局热键

    func registerHotKeys() {
        var eventType = EventTypeSpec(eventClass: OSType(kEventClassKeyboard), eventKind: UInt32(kEventHotKeyPressed))
        hotKeyHandlerStatus = InstallEventHandler(GetApplicationEventTarget(), carbonHotKeyHandler, 1, &eventType, nil, &hotKeyHandlerRef)

        let optionMods = UInt32(optionKey)
        let optionShiftMods = UInt32(optionKey | shiftKey)
        let defs: [(String, UInt32, UInt32, HotKey)] = [
            ("showHide", UInt32(kVK_ANSI_H), optionMods, .showHide),
            ("clickThrough", UInt32(kVK_ANSI_T), optionMods, .clickThrough),
            ("opacityDown", UInt32(kVK_ANSI_Minus), optionMods, .opacityDown),
            ("opacityUp", UInt32(kVK_ANSI_Equal), optionMods, .opacityUp),
            ("clipboard", UInt32(kVK_ANSI_L), optionMods, .clipboard),
            ("mute", UInt32(kVK_ANSI_M), optionMods, .mute),
            ("ghost", UInt32(kVK_ANSI_G), optionMods, .ghost),
            ("loginMode", UInt32(kVK_ANSI_B), optionShiftMods, .loginMode),
            ("playPause", UInt32(kVK_Space), optionMods, .playPause),
            ("nextItem", UInt32(kVK_DownArrow), optionMods, .nextItem),
            ("prevItem", UInt32(kVK_UpArrow), optionMods, .prevItem),
            ("scene1", UInt32(kVK_ANSI_1), optionMods, .scene1),
            ("scene2", UInt32(kVK_ANSI_2), optionMods, .scene2),
            ("scene3", UInt32(kVK_ANSI_3), optionMods, .scene3),
            ("scene4", UInt32(kVK_ANSI_4), optionMods, .scene4),
            ("smartFocus", UInt32(kVK_ANSI_F), optionMods, .smartFocus),
            ("mimicSample", UInt32(kVK_ANSI_C), optionMods, .mimicSample)
        ]
        for (name, keyCode, modifiers, id) in defs {
            var ref: EventHotKeyRef?
            let status = RegisterEventHotKey(keyCode, modifiers, EventHotKeyID(signature: kSignature, id: id.rawValue), GetApplicationEventTarget(), 0, &ref)
            hotKeyStatus.append((name, status))
            if status == noErr { hotKeys.append(ref) } else { log("hotkey \(name) failed: \(status)") }
        }
    }

    func handleHotKey(_ id: UInt32) {
        guard let hotKey = HotKey(rawValue: id) else { return }
        switch hotKey {
        case .showHide: toggleVisibility()
        case .clickThrough: toggleClickThrough()
        case .opacityDown: stepOpacity(-kOpacityStep)
        case .opacityUp: stepOpacity(kOpacityStep)
        case .clipboard: loadClipboard()
        case .mute: toggleMute()
        case .ghost: toggleGhost()
        case .loginMode: toggleLoginMode()
        case .playPause: togglePlayPause()
        case .nextItem: nextItem()
        case .prevItem: prevItem()
        case .scene1: setSceneMode(.shortVideo)
        case .scene2: setSceneMode(.video)
        case .scene3: setSceneMode(.novel)
        case .scene4: setSceneMode(.news)
        case .smartFocus: toggleSmartFocus()
        case .mimicSample: triggerCardMimicCapture()
        }
    }

    // MARK: 穿透态快捷刷片控制（⌥Space / ⌥↓ / ⌥↑）

    func togglePlayPause() {
        if case .novel = currentSource {
            let js = """
            (function () {
              try {
                if (typeof window.__stealthNovelToggleAutoScroll !== 'function') return 'missing';
                var r = window.__stealthNovelToggleAutoScroll();
                if (typeof r === 'boolean') return r ? 'on' : 'off';
                if (typeof r === 'string') return r === 'on' ? 'on' : 'off';
                if (typeof r === 'number') return r ? 'on' : 'off';
                var shadow = !window.__stealthNovelAutoScrollShadow;
                window.__stealthNovelAutoScrollShadow = shadow;
                return shadow ? 'on' : 'off';
              } catch (e) { return 'error'; }
            })()
            """
            webView?.evaluateJavaScript(js) { [weak self] result, _ in
                DispatchQueue.main.async {
                    if (result as? String) == "on" {
                        self?.flash(self?.L("自动滚屏开", "Auto-scroll On") ?? "Auto-scroll On")
                    } else if (result as? String) == "off" {
                        self?.flash(self?.L("自动滚屏关", "Auto-scroll Off") ?? "Auto-scroll Off")
                    } else {
                        self?.flash(self?.L("自动滚屏", "Auto-scroll") ?? "Auto-scroll")
                    }
                }
            }
            return
        }
        if case .video = currentSource, let p = player {
            if p.timeControlStatus == .playing || p.rate > 0 {
                p.pause()
                flash(L("已暂停", "Paused"))
            } else {
                p.play()
                flash(L("播放", "Playing"))
            }
            return
        }
        let js = """
        (function () {
          var vs = document.querySelectorAll('video');
          var found = false;
          for (var i = 0; i < vs.length; i++) {
            var v = vs[i];
            try {
              if (v.paused || v.ended) {
                var pr = v.play();
                if (pr && typeof pr.catch === 'function') pr.catch(function () {});
              } else {
                v.pause();
              }
              found = true;
            } catch (e) {}
          }
          if (!found) {
            try {
              var target = document.activeElement || document.body || document.documentElement;
              var opts = { key: ' ', code: 'Space', keyCode: 32, which: 32, bubbles: true, cancelable: true };
              target.dispatchEvent(new KeyboardEvent('keydown', opts));
              target.dispatchEvent(new KeyboardEvent('keyup', opts));
            } catch (e) {}
          }
          return found;
        })()
        """
        evaluateInAllFrames(js)
        flash(L("播放/暂停", "Play/Pause"))
    }

    func stepLocalVideo(by seconds: Double) {
        guard let p = player else { return }
        let current = p.currentTime().seconds
        guard current.isFinite else { return }
        var target = current + seconds
        if let item = p.currentItem {
            let duration = item.duration.seconds
            if duration.isFinite && duration > 0 {
                target = min(max(0, target), max(0, duration - 0.05))
            } else {
                target = max(0, target)
            }
        } else {
            target = max(0, target)
        }
        let time = CMTime(seconds: target, preferredTimescale: 600)
        p.seek(to: time, toleranceBefore: .zero, toleranceAfter: .zero)
    }

    func dispatchArrow(forward: Bool) {
        let key = forward ? "ArrowDown" : "ArrowUp"
        let keyCode = forward ? 40 : 38
        let js = """
        (function () {
          var key = '\(key)';
          var code = \(keyCode);
          function fire(target) {
            if (!target) return;
            try {
              var opts = { key: key, code: key, keyCode: code, which: code, bubbles: true, cancelable: true };
              target.dispatchEvent(new KeyboardEvent('keydown', opts));
              target.dispatchEvent(new KeyboardEvent('keyup', opts));
            } catch (e) {}
          }
          var target = document.activeElement || document.body || document.documentElement;
          if (target && target.tagName && (target.tagName === 'INPUT' || target.tagName === 'TEXTAREA')) {
            target = document.body || document.documentElement;
          }
          fire(target);
          return true;
        })()
        """
        evaluateInAllFrames(js)
    }

    func scrollWebPage(byFraction fraction: Double) {
        let js = "window.scrollBy({ top: Math.round(window.innerHeight * \(String(format: "%.2f", fraction))), behavior: 'smooth' })"
        webView?.evaluateJavaScript(js, completionHandler: nil)
    }

    func seekWebVideos(by seconds: Double) {
        let delta = String(format: "%.1f", seconds)
        let js = """
        (function () {
          var delta = \(delta);
          var vs = document.querySelectorAll('video');
          var count = 0;
          for (var i = 0; i < vs.length; i++) {
            var v = vs[i];
            try {
              if (!v || !isFinite(v.currentTime)) continue;
              var maxTime = (isFinite(v.duration) && v.duration > 0) ? v.duration - 0.1 : 1e9;
              v.currentTime = Math.max(0, Math.min(maxTime, v.currentTime + delta));
              count++;
            } catch (e) {}
          }
          return count;
        })()
        """
        evaluateInAllFrames(js)
    }

    func nextItem() {
        if case .video = currentSource, player != nil {
            stepLocalVideo(by: 10)
            flash(L("快进 10 秒", "Forward 10s"))
            return
        }
        if case .novel = currentSource {
            webView?.evaluateJavaScript("window.__stealthNovelPage && window.__stealthNovelPage(1)", completionHandler: nil)
            flash(L("下一页", "Next Page"))
            return
        }
        switch sceneMode {
        case .video:
            seekWebVideos(by: 10)
            flash(L("快进 10 秒", "Forward 10s"))
        case .novel:
            scrollWebPage(byFraction: 0.82)
            flash(L("下一页", "Next Page"))
        case .news:
            scrollWebPage(byFraction: 0.72)
            flash(L("向下滚动", "Scroll Down"))
        case .shortVideo:
            dispatchArrow(forward: true)
            flash(L("下一条", "Next"))
        }
    }

    func prevItem() {
        if case .video = currentSource, player != nil {
            stepLocalVideo(by: -10)
            flash(L("快退 10 秒", "Rewind 10s"))
            return
        }
        if case .novel = currentSource {
            webView?.evaluateJavaScript("window.__stealthNovelPage && window.__stealthNovelPage(-1)", completionHandler: nil)
            flash(L("上一页", "Previous Page"))
            return
        }
        switch sceneMode {
        case .video:
            seekWebVideos(by: -10)
            flash(L("快退 10 秒", "Rewind 10s"))
        case .novel:
            scrollWebPage(byFraction: -0.82)
            flash(L("上一页", "Previous Page"))
        case .news:
            scrollWebPage(byFraction: -0.72)
            flash(L("向上滚动", "Scroll Up"))
        case .shortVideo:
            dispatchArrow(forward: false)
            flash(L("上一条", "Previous"))
        }
    }

    // MARK: 菜单动作

    @objc func actionToggleVisibility() { toggleVisibility() }
    @objc func actionToggleInteractiveMode() { toggleClickThrough() }
    @objc func actionToggleLoginMode() { toggleLoginMode() }
    @objc func actionToggleEdgeDockSide() { toggleEdgeDockSide() }
    @objc func actionToggleMute() { toggleMute() }
    @objc func actionToggleGhost() { toggleGhost() }
    @objc func actionSetDisplayMode(_ sender: NSMenuItem) { setDisplayMode(sender.tag) }
    @objc func actionSetLanguage(_ sender: NSMenuItem) { setLanguageMode(sender.tag) }
    @objc func actionSetSceneMode(_ sender: NSMenuItem) {
        guard let mode = SceneMode(rawValue: sender.tag) else { return }
        setSceneMode(mode)
    }
    @objc func actionSetNewsRefreshInterval(_ sender: NSMenuItem) { setNewsRefreshInterval(sender.tag) }
    @objc func actionToggleScreenShareProtection() { toggleScreenShareProtection() }
    @objc func actionTogglePlayPause() { togglePlayPause() }
    @objc func actionNextItem() { nextItem() }
    @objc func actionPrevItem() { prevItem() }
    @objc func actionEdgeDockOpenLink() { openLinkPrompt() }
    @objc func actionEdgeDockOpenVideo() { openLocalVideo() }
    @objc func actionEdgeDockOpenNovel() { openLocalNovelPanel() }
    @objc func actionAddCurrentMark() { addCurrentMark() }
    @objc func actionOpenSavedMark(_ sender: NSMenuItem) {
        guard let target = sender.representedObject as? String,
              let mark = savedMarks.first(where: { $0.target == target }) else { return }
        openSavedMark(mark)
    }
    @objc func actionDeleteMark(_ sender: NSMenuItem) {
        guard let target = sender.representedObject as? String else { return }
        deleteMark(target: target)
    }
    @objc func actionClearAllMarks() { clearAllMarks() }
    @objc func actionClearCookiesCache() { clearCookiesAndCache() }
    @objc func actionSetLineMode(_ sender: NSMenuItem) { setLineMode(sender.tag) }
    @objc func actionSampleMimicBackground() { sampleMimicBackground() }
    @objc func actionCaptureBackgroundCardMimic() { triggerCardMimicCapture() }
    @objc func actionToggleSmartFocus() { toggleSmartFocus() }
    @objc func actionToggleAutoFitAspect() { toggleAutoFitAspect() }
    @objc func actionOpacityUp() { stepOpacity(kOpacityStep) }
    @objc func actionOpacityDown() { stepOpacity(-kOpacityStep) }
    @objc func actionSetOpacityPercent(_ sender: NSMenuItem) { setOpacity(CGFloat(sender.tag) / 100.0) }
    @objc func actionLoadClipboard() { loadClipboard() }
    @objc func actionOpenLinkPrompt() { openLinkPrompt() }
    @objc func actionOpenLocalVideo() { openLocalVideo() }
    @objc func actionOpenLocalNovel() { openLocalNovelPanel() }
    @objc func actionReload() { reloadCurrent() }

    @objc func actionResetFrame() {
        window.setFrame(defaultFrame(for: sceneMode), display: true)
        positionEdgeDock()
        saveFrame()
    }

    @objc func actionGoHome() {
        showStartPage()
        window.orderFrontRegardless()
    }

    @objc func actionQuit() { NSApp.terminate(nil) }

    func reloadCurrent() {
        switch currentSource {
        case .web:
            webView.reload()
        case .video(let url):
            playLocalVideo(url)
        case .novel(let url):
            openLocalNovel(url)
        case .none:
            showStartPage()
        }
    }

    // MARK: 输入解析

    func openLinkPrompt() {
        let alert = NSAlert()
        alert.messageText = L("打开链接", "Open Link")
        alert.informativeText = L("粘贴网页链接（抖音分享文案也行）；本地视频请用「打开本地视频…」。", "Paste a web link (Douyin share text also works). For local videos, use \"Open Local Video…\".")
        alert.alertStyle = .informational
        alert.addButton(withTitle: L("打开", "Open"))
        alert.addButton(withTitle: L("取消", "Cancel"))
        let field = NSTextField(frame: NSRect(x: 0, y: 0, width: 420, height: 24))
        field.font = NSFont.systemFont(ofSize: 14)
        field.placeholderString = "https://www.douyin.com/"
        if let s = NSPasteboard.general.string(forType: .string) { field.stringValue = s }
        alert.accessoryView = field
        alert.window.initialFirstResponder = field
        NSApp.activate(ignoringOtherApps: true)
        let response = alert.runModal()
        if response == .alertFirstButtonReturn {
            let text = field.stringValue.trimmingCharacters(in: .whitespacesAndNewlines)
            if !text.isEmpty { loadSource(from: text) }
        }
    }

    func openLocalVideo() {
        let panel = NSOpenPanel()
        panel.canChooseFiles = true
        panel.canChooseDirectories = false
        panel.allowsMultipleSelection = false
        panel.allowedContentTypes = [.movie, .video]
        panel.message = L("选择要播放的视频（mp4 / mov / m4v）", "Choose a video to play (mp4 / mov / m4v)")
        NSApp.activate(ignoringOtherApps: true)
        if panel.runModal() == .OK, let url = panel.url {
            playLocalVideo(url)
        }
    }

    func loadClipboard() {
        let board = NSPasteboard.general
        if let urls = board.readObjects(forClasses: [NSURL.self], options: [NSPasteboard.ReadingOptionKey.urlReadingFileURLsOnly: true]) as? [URL],
           let file = urls.first(where: { FileManager.default.fileExists(atPath: $0.path) }) {
            if file.pathExtension.lowercased() == "txt" {
                openLocalNovel(file)
            } else {
                playLocalVideo(file)
            }
            return
        }
        guard let text = board.string(forType: .string), !text.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty else {
            flash(L("剪贴板是空的", "Clipboard is empty"))
            return
        }
        loadSource(from: text)
    }

    func loadSource(from raw: String) {
        guard let url = extractFirstURL(from: raw) else {
            flash(L("没找到链接", "No link found"))
            return
        }
        if url.isFileURL {
            if url.pathExtension.lowercased() == "txt" {
                openLocalNovel(url)
            } else {
                playLocalVideo(url)
            }
        } else if let scheme = url.scheme?.lowercased(), scheme == "http" || scheme == "https" {
            loadWeb(url)
        } else {
            flash(L("不支持的链接", "Unsupported link"))
        }
    }

    func extractFirstURL(from text: String) -> URL? {
        let trimmed = text.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty else { return nil }
        if let direct = URL(string: trimmed), let scheme = direct.scheme?.lowercased(), ["http", "https", "file"].contains(scheme) {
            return direct
        }
        let expanded = (trimmed as NSString).expandingTildeInPath
        if !trimmed.contains("\n"), FileManager.default.fileExists(atPath: expanded) {
            return URL(fileURLWithPath: expanded)
        }
        let ns = text as NSString
        if let detector = try? NSDataDetector(types: NSTextCheckingResult.CheckingType.link.rawValue) {
            let matches = detector.matches(in: text, options: [], range: NSRange(location: 0, length: ns.length))
            for match in matches {
                if let url = match.url, let scheme = url.scheme?.lowercased(), scheme == "http" || scheme == "https" {
                    return url
                }
            }
        }
        if let regex = try? NSRegularExpression(pattern: "https?://[^\\s<>\"'）】]+", options: []) {
            let range = NSRange(location: 0, length: ns.length)
            if let match = regex.firstMatch(in: text, options: [], range: range), let r = Range(match.range, in: text) {
                var candidate = String(text[r])
                while let last = candidate.last, ".,;!?)，。；！%".contains(last) { candidate.removeLast() }
                if let url = URL(string: candidate) { return url }
            }
        }
        return nil
    }

    // MARK: 内容加载

    func showStartPage() {
        stopVideo()
        currentSource = nil
        showingNotice = true
        if let wv = webView { wv.isHidden = false }
        if let url = Bundle.main.url(forResource: "start", withExtension: "html") {
            webView.loadFileURL(url, allowingReadAccessTo: url.deletingLastPathComponent())
        } else {
            log("start.html missing in bundle")
            let fallbackTitle = L("摸鱼播放器", "LazyScout")
            let fallbackBody = L("start.html 缺失。<br>按 ⌥L 读取剪贴板链接。", "start.html is missing.<br>Press ⌥L to load a link from the clipboard.")
            webView.loadHTMLString("<html><body style='margin:0;background:rgba(13,15,20,0.62);color:#f5f6f8;font-family:-apple-system,sans-serif'><div style='padding:40px 28px'><h1 style='font-size:24px'>\(fallbackTitle)</h1><p style='color:rgba(255,255,255,0.6);line-height:1.8'>\(fallbackBody)</p></div></body></html>", baseURL: nil)
        }
        applyAlpha()
        applyGhost()
        applyMuted()
        refreshNewsAutoRefreshTimer()
        saveState()
        refreshEdgeDock()
    }

    func loadWeb(_ url: URL) {
        stopVideo()
        currentSource = .web(url)
        showingNotice = false
        webView.isHidden = false
        webView.load(URLRequest(url: url))
        applyAlpha()
        saveState()
        window.orderFrontRegardless()
        applyGhost()
        applyMuted()
        refreshNewsAutoRefreshTimer()
        refreshEdgeDock()
    }

    func stopVideo() {
        player?.pause()
        player = nil
        ghostTimer?.invalidate()
        ghostTimer = nil
        videoOutput = nil
        videoPreferredTransform = .identity
        NotificationCenter.default.removeObserver(self, name: AVPlayerItem.didPlayToEndTimeNotification, object: nil)
        videoView?.playerLayer.player = nil
        videoView?.playerLayer.isHidden = false
        videoView?.ghostLayer.isHidden = true
        videoView?.ghostLayer.contents = nil
        videoView?.isHidden = true
    }

    func playLocalVideo(_ url: URL) {
        let fileManager = FileManager.default
        guard fileManager.fileExists(atPath: url.path) else {
            flash(L("文件不存在", "File not found"))
            return
        }
        let ext = url.pathExtension.lowercased()
        guard ["mp4", "mov", "m4v"].contains(ext) else {
            flash(L("只支持 mp4 / mov / m4v", "Only mp4 / mov / m4v are supported"))
            return
        }
        ensureVideoView()
        guard let videoView = videoView else { return }
        // 从网页切到本地视频前：暂停页面里所有帧的音视频并卸载页面，避免后台网页继续出声/解码/跑定时器
        pauseWebMedia()
        webView.loadHTMLString("", baseURL: nil)
        ghostFrames.removeAll()
        webView.isHidden = true
        videoView.isHidden = false
        showingNotice = false
        currentSource = .video(url)

        player?.pause()
        videoView.playerLayer.player = nil
        NotificationCenter.default.removeObserver(self, name: AVPlayerItem.didPlayToEndTimeNotification, object: nil)

        let item = AVPlayerItem(url: url)
        let output = AVPlayerItemVideoOutput(pixelBufferAttributes: [kCVPixelBufferPixelFormatTypeKey as String: kCVPixelFormatType_32BGRA])
        output.suppressesPlayerRendering = false
        item.add(output)
        videoOutput = output
        let p = AVPlayer(playerItem: item)
        p.actionAtItemEnd = .none
        p.isMuted = muted
        NotificationCenter.default.addObserver(self, selector: #selector(videoDidEnd(_:)), name: AVPlayerItem.didPlayToEndTimeNotification, object: item)
        player = p
        videoView.playerLayer.player = p
        videoPreferredTransform = .identity
        item.asset.loadTracks(withMediaType: .video) { [weak self] tracks, _ in
            guard let track = tracks?.first else { return }
            Task {
                let transform = (try? await track.load(.preferredTransform)) ?? CGAffineTransform.identity
                let naturalSize = (try? await track.load(.naturalSize)) ?? .zero
                DispatchQueue.main.async {
                    guard let self = self, case .video(let currentURL) = self.currentSource, currentURL == url else { return }
                    self.videoPreferredTransform = transform
                    let transformed = naturalSize.applying(transform)
                    let videoWidth = abs(transformed.width)
                    let videoHeight = abs(transformed.height)
                    if videoWidth >= 64, videoHeight >= 64 {
                        self.fitWindowToAspect(videoWidth / videoHeight)
                    }
                }
            }
        }
        p.play()

        applyAlpha()
        saveState()
        window.orderFrontRegardless()
        applyGhost()
        applyMuted()
        refreshNewsAutoRefreshTimer()
        refreshEdgeDock()
    }

    @objc func videoDidEnd(_ note: Notification) {
        player?.seek(to: .zero)
        player?.play()
    }

    // MARK: WKWebView 代理

    func webView(_ webView: WKWebView, didStartProvisionalNavigation navigation: WKNavigation!) {
        ghostFrames.removeAll()
    }

    func webView(_ webView: WKWebView, didCommit navigation: WKNavigation!) {
        applyGhost()
        applyMuted()
        applyWebLanguage()
    }

    func webView(_ webView: WKWebView, didFinish navigation: WKNavigation!) {
        applyGhost()
        applyMuted()
        applyWebLanguage()
        if case .novel = currentSource {
            if !novelContentInjected { injectNovelContent() }
            applyNovelStyle()
        }
        if selftest { selftestSnapshotNow() }
    }

    func webView(_ webView: WKWebView, didFail navigation: WKNavigation!, withError error: Error) {
        handleWebFailure(error)
    }

    func webView(_ webView: WKWebView, didFailProvisionalNavigation navigation: WKNavigation!, withError error: Error) {
        handleWebFailure(error)
    }

    func handleWebFailure(_ error: Error) {
        let ns = error as NSError
        if ns.domain == NSURLErrorDomain && ns.code == NSURLErrorCancelled { return }
        log("web failure: \(ns.localizedDescription)")
        flash(L("加载失败", "Failed to load"))
        if selftest && !selftestSnapshotStarted {
            selftestRecord("webview.load", false, ns.localizedDescription)
            selftestSnapshotNow()
        }
    }

    func webView(_ webView: WKWebView, createWebViewWith configuration: WKWebViewConfiguration, for navigationAction: WKNavigationAction, windowFeatures: WKWindowFeatures) -> WKWebView? {
        if navigationAction.targetFrame == nil, let url = navigationAction.request.url, let scheme = url.scheme?.lowercased(), scheme == "http" || scheme == "https" {
            webView.load(URLRequest(url: url))
        }
        return nil
    }

    // MARK: 自检

    func selftestRecord(_ name: String, _ ok: Bool, _ detail: String = "") {
        selftestChecks.append(["name": name, "ok": ok, "detail": detail])
    }

    func runSelfTest() {
        selftestChecks = []

        selftestRecord("window.level", window.level == .floating, "\(window.level.rawValue)")
        selftestRecord("window.transparent", !window.isOpaque && !window.hasShadow, "opaque=\(window.isOpaque) shadow=\(window.hasShadow)")
        selftestRecord("window.titlebar", window.titlebarAppearsTransparent, "")
        selftestRecord("window.spaces", window.collectionBehavior.contains(.canJoinAllSpaces) && window.collectionBehavior.contains(.fullScreenAuxiliary), "\(window.collectionBehavior.rawValue)")
        selftestRecord("window.clickThrough.default", window.ignoresMouseEvents, "ignores=\(window.ignoresMouseEvents)")
        selftestRecord("window.frame", window.frame.width >= 200 && window.frame.height >= 200, NSStringFromRect(window.frame))
        // 侧边可收起微圆点栏（Edge Dot Dock）：默认收起单点、展开 6 个操作按钮、再次点击收起、拖动跟随与左右切换
        let dockScreen = NSScreen.main ?? NSScreen.screens.first
        let dockVisible = dockScreen?.visibleFrame ?? NSRect(x: 0, y: 0, width: 1440, height: 900)
        let originalFrameForDock = window.frame
        let dockTestW = min(520, max(240, dockVisible.width - 240))
        let dockTestH = min(360, max(220, dockVisible.height - 180))
        let dockTestFrame = NSRect(
            x: dockVisible.minX + max(40, (dockVisible.width - dockTestW) / 2 - 120),
            y: dockVisible.minY + max(40, (dockVisible.height - dockTestH) / 2 - 80),
            width: dockTestW,
            height: dockTestH
        )
        window.setFrame(dockTestFrame, display: false)
        edgeDockSide = "right"
        edgeDockExpanded = false
        refreshEdgeDock()
        positionEdgeDock()
        if let dockPanel = edgeDockPanel, let dockView = edgeDockView {
            let dockBaseOK = dockPanel.parent === window
                && !dockPanel.ignoresMouseEvents
                && !dockPanel.isOpaque
                && !dockPanel.hasShadow
                && dockPanel.level == .floating
                && dockPanel.collectionBehavior.contains(.canJoinAllSpaces)
                && dockPanel.collectionBehavior.contains(.fullScreenAuxiliary)
                && dockPanel.sharingType == (hideFromScreenShare ? NSWindow.SharingType.none : NSWindow.SharingType.readOnly)
            let collapsedOK = !edgeDockExpanded
                && !dockView.isExpanded
                && dockView.visibleDotCount == 1
                && dockView.visibleActionButtonCount == 0
                && dockView.actionButtonCount == kEdgeDockActionCount
                && abs(dockPanel.frame.width - kEdgeDockWidth) < 0.5
                && abs(dockPanel.frame.height - kEdgeDockDotHeight) < 0.5
            let rightPlaceOK = abs(dockPanel.frame.maxY - window.frame.maxY) <= 1.0
                && abs(dockPanel.frame.minX - window.frame.maxX) <= 1.0
                && dockPanel.frame.minX >= dockVisible.minX - 0.5
                && dockPanel.frame.maxX <= dockVisible.maxX + 0.5
                && dockPanel.frame.minY >= dockVisible.minY - 0.5
                && dockPanel.frame.maxY <= dockVisible.maxY + 0.5
            selftestRecord("edgeDock.defaultCollapsed", dockBaseOK && collapsedOK && rightPlaceOK, "base=\(dockBaseOK) collapsed=\(collapsedOK) right=\(rightPlaceOK) frame=\(NSStringFromRect(dockPanel.frame))")

            dockView.onMainDotClick?()
            let expandedHeight = kEdgeDockDotHeight + CGFloat(kEdgeDockActionCount) * kEdgeDockActionRowHeight
            let expandedOK = edgeDockExpanded
                && dockView.isExpanded
                && dockView.visibleDotCount == 8
                && dockView.visibleActionButtonCount == 7
                && abs(dockPanel.frame.height - expandedHeight) < 0.5
                && abs(dockPanel.frame.maxY - window.frame.maxY) <= 1.0
                && dockPanel.frame.minY >= dockVisible.minY - 0.5
            dockView.onMainDotClick?()
            let reCollapsedOK = !edgeDockExpanded
                && !dockView.isExpanded
                && dockView.visibleDotCount == 1
                && abs(dockPanel.frame.height - kEdgeDockDotHeight) < 0.5
            selftestRecord("edgeDock.expandCollapse", expandedOK && reCollapsedOK, "expanded=\(expandedOK) collapsed=\(reCollapsedOK)")

            let originBefore = window.frame.origin
            moveWindow(by: CGSize(width: -40, height: -30))
            let movedOrigin = window.frame.origin
            let movedOK = abs(movedOrigin.x - originBefore.x + 40) < 0.5 && abs(movedOrigin.y - originBefore.y + 30) < 0.5
            let followsOK = abs(dockPanel.frame.maxY - window.frame.maxY) <= 1.0
                && abs(dockPanel.frame.minX - window.frame.maxX) <= 1.0
            moveWindow(by: CGSize(width: 40, height: 30))
            let restoredOK = abs(window.frame.origin.x - originBefore.x) < 0.5 && abs(window.frame.origin.y - originBefore.y) < 0.5
            selftestRecord("edgeDock.drag", movedOK && followsOK && restoredOK && kEdgeDockDragThreshold == 3, "moved=\(movedOK) follows=\(followsOK) restored=\(restoredOK) threshold=\(kEdgeDockDragThreshold)")

            toggleEdgeDockSide()
            let leftOK = edgeDockSide == "left"
                && abs(dockPanel.frame.maxX - window.frame.minX) <= 1.0
                && abs(dockPanel.frame.maxY - window.frame.maxY) <= 1.0
                && dockPanel.frame.minX >= dockVisible.minX - 0.5
            toggleEdgeDockSide()
            let backRightOK = edgeDockSide == "right" && abs(dockPanel.frame.minX - window.frame.maxX) <= 1.0
            selftestRecord("edgeDock.side", leftOK && backRightOK, "left=\(leftOK) right=\(backRightOK) side=\(edgeDockSide)")

            // v0.4.1：第 6 颗 Mark 切换按钮与第二列 Mark 微圆点列
            let savedMarksForTest = savedMarks
            let savedEdgeDockSideForTest = edgeDockSide
            let savedNoticeForMarkTest = showingNotice
            edgeDockSide = "right"
            edgeDockExpanded = false
            markDockExpanded = false
            savedMarks = []
            refreshEdgeDock()
            positionEdgeDock()
            let markButtonOK = dockView.actionButtonCount == 7
                && dockView.actionSymbols.count == 7
                && dockView.actionSymbols[4] == "eyedropper"
                && (dockView.actionSymbols[6] == "star.fill" || dockView.actionSymbols[6] == "bookmark.fill")
                && dockView.actionTooltips.count == 7
            dockView.onMainDotClick?()
            let mainExpandedForMark = edgeDockExpanded && dockView.isExpanded && dockView.visibleActionButtonCount == 7
            let widthBeforeMark = dockPanel.frame.width
            dockView.onAction?(7)
            let addRect = dockView.addMarkRect()
            let markFocusOK = markDockExpanded
                && dockView.markDockExpanded
                && dockView.visibleMarkButtonCount == 1
                && abs(dockPanel.frame.width - kEdgeDockWidth * 2) < 0.5
                && abs(widthBeforeMark - kEdgeDockWidth) < 0.5
                && addRect.width > 0
                && addRect.minX >= -0.5
                && addRect.maxX <= dockView.bounds.width + 0.5
                && addRect.maxY <= dockView.bounds.height + 0.5
                && dockPanel.frame.minX >= dockVisible.minX - 0.5
                && dockPanel.frame.maxX <= dockVisible.maxX + 0.5
            let markToggleOK = markButtonOK && mainExpandedForMark && markFocusOK
            selftestRecord("edgeDock.markToggle", markToggleOK, "button=\(markButtonOK) expanded=\(mainExpandedForMark) mark=\(markFocusOK) width=\(dockPanel.frame.width) addRect=\(NSStringFromRect(addRect))")

            // badge 生成规则：跳过 www.、英文大写、中文取首字
            let badgeOK = makeMarkBadge(from: "www.youtube.com") == "Y"
                && makeMarkBadge(from: "Bilibili") == "B"
                && makeMarkBadge(from: "netflix.com") == "N"
                && makeMarkBadge(from: "抖音") == "抖"
            // 首页 / 无内容不可收藏
            showingNotice = true
            currentSource = nil
            addCurrentMark()
            let emptyMarkOK = savedMarks.isEmpty
            showingNotice = false
            // 添加 + 去重更新（移到最前、场景记忆）+ 上限 12 条 / 可见前 8 条 + 删除
            let firstMark = upsertMark(target: "https://www.douyin.com/", title: "抖音", sourceKind: "web", sceneRaw: SceneMode.shortVideo.rawValue)
            let addOK = !firstMark.updated
                && savedMarks.count == 1
                && firstMark.mark.badge == "抖"
                && firstMark.mark.sourceKind == "web"
                && firstMark.mark.sceneMode == SceneMode.shortVideo.rawValue
            let secondMark = upsertMark(target: "/tmp/lazyscout-mark-test.mp4", title: "MyVideo", sourceKind: "video", sceneRaw: SceneMode.video.rawValue)
            let addSecondOK = !secondMark.updated
                && savedMarks.count == 2
                && savedMarks.first?.target == "/tmp/lazyscout-mark-test.mp4"
                && secondMark.mark.badge == "M"
            let dupMark = upsertMark(target: "https://www.douyin.com/", title: "抖音新版", sourceKind: "web", sceneRaw: SceneMode.news.rawValue)
            let dedupOK = dupMark.updated
                && savedMarks.count == 2
                && savedMarks.first?.target == "https://www.douyin.com/"
                && savedMarks.first?.title == "抖音新版"
                && savedMarks.first?.badge == "抖"
                && savedMarks.first?.sceneMode == SceneMode.news.rawValue
            deleteMark(target: "https://www.douyin.com/")
            let deleteOK = savedMarks.count == 1
                && !savedMarks.contains(where: { $0.target == "https://www.douyin.com/" })
                && savedMarks.first?.target == "/tmp/lazyscout-mark-test.mp4"
            for i in 0..<15 {
                _ = upsertMark(target: "https://example.com/\(i)", title: "站点\(i)", sourceKind: "web", sceneRaw: SceneMode.shortVideo.rawValue)
            }
            let capOK = savedMarks.count == kMaxSavedMarks && visibleSavedMarks.count == kEdgeDockMaxVisibleMarks
            deleteMark(target: "https://example.com/14")
            let trimOK = savedMarks.count == kMaxSavedMarks - 1
                && !savedMarks.contains(where: { $0.target == "https://example.com/14" })
            refreshEdgeDock()
            let viewMarksOK = dockView.markBadges.count == kEdgeDockMaxVisibleMarks
                && dockView.visibleMarkButtonCount == 1 + kEdgeDockMaxVisibleMarks
                && dockView.markDockExpanded
            let expectedTall = max(
                kEdgeDockDotHeight + CGFloat(kEdgeDockActionCount) * kEdgeDockActionRowHeight,
                kEdgeDockDotHeight + CGFloat(1 + kEdgeDockMaxVisibleMarks) * kEdgeDockActionRowHeight
            )
            let panelTallOK = abs(dockPanel.frame.height - expectedTall) < 0.5
                && dockPanel.frame.minY >= dockVisible.minY - 0.5
                && dockPanel.frame.maxY <= dockVisible.maxY + 0.5
            // 再次点击顶部主小点：主列与第二列同时收起
            dockView.onMainDotClick?()
            let collapseBothOK = !edgeDockExpanded
                && !markDockExpanded
                && !dockView.isExpanded
                && !dockView.markDockExpanded
                && dockView.visibleMarkButtonCount == 0
                && abs(dockPanel.frame.width - kEdgeDockWidth) < 0.5
                && abs(dockPanel.frame.height - kEdgeDockDotHeight) < 0.5
            selftestRecord("edgeDock.markAddAndCollapse", badgeOK && emptyMarkOK && addOK && addSecondOK && dedupOK && deleteOK && capOK && trimOK && viewMarksOK && panelTallOK && collapseBothOK, "badge=\(badgeOK) empty=\(emptyMarkOK) add=\(addOK)/\(addSecondOK) dedup=\(dedupOK) delete=\(deleteOK) cap=\(capOK) trim=\(trimOK) view=\(viewMarksOK) tall=\(panelTallOK) collapse=\(collapseBothOK)")

            // 状态栏菜单：收藏 Mark 子菜单与清除登录态/缓存
            rebuildStatusMenu()
            let clearCookiesOK = clearCookiesItem != nil
                && clearCookiesItem?.action == #selector(actionClearCookiesCache)
                && clearCookiesItem?.target === self
                && ((clearCookiesItem?.title.contains("清除网站登录态与缓存") ?? false) || (clearCookiesItem?.title.contains("Clear Cookies & Cache") ?? false))
            let marksMenuOK = marksRootItem?.submenu != nil
                && addMarkMenuItem?.action == #selector(actionAddCurrentMark)
                && addMarkMenuItem?.target === self
                && marksMenuItems.count == savedMarks.count
                && marksMenuItems.first?.action == #selector(actionOpenSavedMark(_:))
                && marksMenuItems.first?.target === self
                && clearAllMarksItem?.action == #selector(actionClearAllMarks)
                && clearAllMarksItem?.target === self
                && ((marksRootItem?.title.contains("收藏") ?? false) || (marksRootItem?.title.contains("Marks") ?? false))
            selftestRecord("menu.clearCookies", clearCookiesOK && marksMenuOK, "cookies=\(clearCookiesOK) marks=\(marksMenuOK) count=\(marksMenuItems.count)")

            savedMarks = savedMarksForTest
            markDockExpanded = false
            edgeDockExpanded = false
            edgeDockSide = savedEdgeDockSideForTest
            showingNotice = savedNoticeForMarkTest
            refreshEdgeDock()
            positionEdgeDock()
        } else {
            selftestRecord("edgeDock.panel", false, "edge dock not created")
        }
        window.setFrame(originalFrameForDock, display: false)
        positionEdgeDock()
        selftestRecord("webview.ua", (webView.customUserAgent ?? "").contains("Safari/605.1.15"), webView.customUserAgent ?? "nil")
        selftestRecord("webview.autoplay", webView.configuration.mediaTypesRequiringUserActionForPlayback.isEmpty, "\(webView.configuration.mediaTypesRequiringUserActionForPlayback)")
        selftestRecord("bundle.startPage", Bundle.main.url(forResource: "start", withExtension: "html") != nil, Bundle.main.resourcePath ?? "nil")
        selftestRecord("bundle.novelPage", Bundle.main.url(forResource: "novel", withExtension: "html") != nil, Bundle.main.resourcePath ?? "nil")

        // 二态极简合并：⌥T（以及侧边第 1 颗小点、兼容别名 ⌥⇧B）操作态 ↔ 摸鱼态
        let savedInteractiveDisplay = displayMode
        let savedInteractiveOpacity = opacity
        let savedInteractiveClick = clickThrough
        let savedInteractiveLogin = loginModeActive
        let savedInteractiveNotice = showingNotice
        showingNotice = false
        loginModeActive = false
        clickThrough = true
        displayMode = 1
        opacity = 0.30
        applyGhost()
        applyClickThrough()
        applyAlpha()
        updateMenuStates()
        let stealthFocusBefore = effectiveSmartFocus()
        // ⌥T：摸鱼操作（保持线稿/拟态与透明度不变，仅关闭穿透并暂停 Smart Focus 让网页可点）
        toggleClickThrough()
        let enterStealthOpOK = !clickThrough
            && !loginModeActive
            && window.ignoresMouseEvents == false
            && !effectiveSmartFocus()
            && displayMode == 1
            && abs(opacity - 0.30) < 0.0001
            && edgeDockView?.interactiveActive == true
        toggleClickThrough()
        let exitStealthOpOK = clickThrough
            && !loginModeActive
            && window.ignoresMouseEvents == true
            && effectiveSmartFocus()
            && displayMode == 1
            && abs(opacity - 0.30) < 0.0001
            && edgeDockView?.interactiveActive == false
        selftestRecord("interactiveMode.toggle", stealthFocusBefore && enterStealthOpOK && exitStealthOpOK, "stealthFocus=\(stealthFocusBefore) enter=\(enterStealthOpOK) exit=\(exitStealthOpOK)")
        // ⌥T 进摸鱼操作、⌥⇧B 进全彩登录模式、再按 ⌥T 一键安全退出回到摸鱼穿透
        handleHotKey(HotKey.clickThrough.rawValue)
        let hotkeyTEnterOK = !clickThrough && !loginModeActive && window.ignoresMouseEvents == false && displayMode == 1 && abs(opacity - 0.30) < 0.0001 && !effectiveSmartFocus()
        handleHotKey(HotKey.loginMode.rawValue)
        let hotkeyLoginEnterOK = !clickThrough && loginModeActive && window.ignoresMouseEvents == false && displayMode == 0 && opacity == 1.0 && !effectiveSmartFocus()
        handleHotKey(HotKey.clickThrough.rawValue)
        let hotkeyExitOK = clickThrough && !loginModeActive && window.ignoresMouseEvents == true && effectiveSmartFocus() && displayMode == 1 && abs(opacity - 0.30) < 0.0001
        selftestRecord("interactiveMode.hotkeys", hotkeyTEnterOK && hotkeyLoginEnterOK && hotkeyExitOK, "t=\(hotkeyTEnterOK) login=\(hotkeyLoginEnterOK) exit=\(hotkeyExitOK)")
        displayMode = 0
        clickThrough = false
        opacity = 1.0
        loginModeActive = false
        toggleLoginMode()
        let fallbackEnterOK = !clickThrough && loginModeActive && displayMode == 0 && opacity == 1.0 && !effectiveSmartFocus()
        toggleLoginMode()
        let fallbackExitOK = clickThrough && !loginModeActive && displayMode == kDefaultDisplayMode && abs(opacity - kDefaultOpacity) < 0.0001 && effectiveSmartFocus()
        selftestRecord("interactiveMode.fallback", fallbackEnterOK && fallbackExitOK, "enter=\(fallbackEnterOK) exit=\(fallbackExitOK)")
        displayMode = savedInteractiveDisplay
        opacity = savedInteractiveOpacity
        clickThrough = savedInteractiveClick
        loginModeActive = savedInteractiveLogin
        showingNotice = savedInteractiveNotice
        applyGhost()
        applyClickThrough()
        applyAlpha()
        updateMenuStates()

        // 静音开关（默认静音，防止摸鱼时突然出声）+ 侧边小点声音图标同步
        selftestRecord("mute.default", muted == kDefaultMuted, "muted=\(muted)")
        let savedMuted = muted
        setMuted(false, announce: false)
        let unmutedOK = muted == false
        let unmuteIconOK = edgeDockView?.actionSymbols.count == 7 && edgeDockView?.actionSymbols[2] == "speaker.wave.2.fill"
        setMuted(true, announce: false)
        let mutedOK = muted == true
        let muteIconOK = edgeDockView?.actionSymbols.count == 7 && edgeDockView?.actionSymbols[2] == "speaker.slash.fill"
        selftestRecord("mute.toggle", unmutedOK && mutedOK && unmuteIconOK && muteIconOK, "off=\(unmutedOK) on=\(mutedOK) icons=\(unmuteIconOK)/\(muteIconOK)")
        muted = savedMuted
        applyMuted()
        let muteScripts = webView.configuration.userContentController.userScripts.filter { $0.source.contains("__stealthApplyMute") }
        let muteScriptStartOK = muteScripts.contains { script in
            script.injectionTime == .atDocumentStart
                && !script.isForMainFrameOnly
                && script.source.contains("typeof window.__stealthMuted === 'undefined'")
                && script.source.contains("__stealthCollectMedia")
                && script.source.contains("shadowRoot")
                && script.source.contains("volumechange")
                && script.source.contains("playing")
                && script.source.contains("loadedmetadata")
        }
        selftestRecord("mute.scriptStart", muteScriptStartOK, "scripts=\(muteScripts.count)")

        // 防投屏 / 防录屏隐身
        let shareDefaultOK = window.sharingType == NSWindow.SharingType.none
            && edgeDockPanel?.sharingType == NSWindow.SharingType.none
            && (hudPanel?.sharingType == NSWindow.SharingType.none)
        let savedHideFromScreenShare = hideFromScreenShare
        hideFromScreenShare = false
        applyScreenShareProtection()
        let shareReadOnlyOK = window.sharingType == NSWindow.SharingType.readOnly
            && edgeDockPanel?.sharingType == NSWindow.SharingType.readOnly
            && (hudPanel?.sharingType == NSWindow.SharingType.readOnly)
        hideFromScreenShare = savedHideFromScreenShare
        applyScreenShareProtection()
        let shareRestoredOK = window.sharingType == (savedHideFromScreenShare ? NSWindow.SharingType.none : NSWindow.SharingType.readOnly)
        selftestRecord("window.screenShareProtection", shareDefaultOK && shareReadOnlyOK && shareRestoredOK, "default=\(shareDefaultOK) readOnly=\(shareReadOnlyOK) restored=\(shareRestoredOK)")

        // 魔术布（三档显示模式：0 原色 1 线稿 2 灰度隐身）
        selftestRecord("ghost.default", displayMode == kDefaultDisplayMode, "displayMode=\(displayMode)")
        let savedDisplayMode = displayMode
        setDisplayMode(0, announce: false)
        let modeOff = displayMode == 0
        setDisplayMode(1, announce: false)
        let modeLine = displayMode == 1
        setDisplayMode(2, announce: false)
        let modeGray = displayMode == 2
        selftestRecord("ghost.toggle", modeOff && modeLine && modeGray, "off=\(modeOff) line=\(modeLine) gray=\(modeGray)")
        setDisplayMode(1, announce: false)
        cycleDisplayMode(announce: false)
        let cycleToGray = displayMode == 2
        cycleDisplayMode(announce: false)
        let cycleToColor = displayMode == 0
        cycleDisplayMode(announce: false)
        let cycleToLine = displayMode == 1
        selftestRecord("displayMode.cycle", cycleToGray && cycleToColor && cycleToLine, "line->gray=\(cycleToGray) gray->color=\(cycleToColor) color->line=\(cycleToLine)")
        displayMode = savedDisplayMode
        applyGhost()
        let savedLineMode = lineMode
        setLineMode(1)
        let darkLineOK = ghostLineColor() < 0.1
        setLineMode(2)
        let lightLineOK = ghostLineColor() > 0.9
        lineMode = savedLineMode
        applyGhost()
        updateMenuStates()
        selftestRecord("ghost.lineColor", darkLineOK && lightLineOK, "dark=\(darkLineOK) light=\(lightLineOK)")

        // 零权限拟态提取：浅色背景提取深色柔和线，深色背景提取亮色柔和线
        func mimicLum(_ r: Double, _ g: Double, _ b: Double) -> Double {
            0.2126 * r + 0.7152 * g + 0.0722 * b
        }
        let extWhite = computeMimicLineRGB(from: NSColor(srgbRed: 1.0, green: 1.0, blue: 1.0, alpha: 1.0))
        let extLightBlue = computeMimicLineRGB(from: NSColor(srgbRed: 232.0 / 255.0, green: 241.0 / 255.0, blue: 250.0 / 255.0, alpha: 1.0))
        let whiteLum = mimicLum(extWhite.r, extWhite.g, extWhite.b)
        let lightBlueLum = mimicLum(extLightBlue.r, extLightBlue.g, extLightBlue.b)
        let mimicLightOK = !extWhite.isDarkBg
            && !extLightBlue.isDarkBg
            && extWhite.bgHex == "#FFFFFF"
            && extLightBlue.bgHex == "#E8F1FA"
            && whiteLum < 0.35
            && lightBlueLum < 0.35
        selftestRecord("mimic.extractLight", mimicLightOK, "white=\(extWhite.lineHex) lum=\(String(format: "%.3f", whiteLum)) blue=\(extLightBlue.lineHex) lum=\(String(format: "%.3f", lightBlueLum))")

        let extDarkGray = computeMimicLineRGB(from: NSColor(srgbRed: 30.0 / 255.0, green: 30.0 / 255.0, blue: 30.0 / 255.0, alpha: 1.0))
        let extDarkGreen = computeMimicLineRGB(from: NSColor(srgbRed: 15.0 / 255.0, green: 42.0 / 255.0, blue: 29.0 / 255.0, alpha: 1.0))
        let darkGrayLum = mimicLum(extDarkGray.r, extDarkGray.g, extDarkGray.b)
        let darkGreenLum = mimicLum(extDarkGreen.r, extDarkGreen.g, extDarkGreen.b)
        let mimicDarkOK = extDarkGray.isDarkBg
            && extDarkGreen.isDarkBg
            && extDarkGray.bgHex == "#1E1E1E"
            && extDarkGreen.bgHex == "#0F2A1D"
            && darkGrayLum > 0.60
            && darkGreenLum > 0.60
        selftestRecord("mimic.extractDark", mimicDarkOK, "gray=\(extDarkGray.lineHex) lum=\(String(format: "%.3f", darkGrayLum)) green=\(extDarkGreen.lineHex) lum=\(String(format: "%.3f", darkGreenLum))")

        // v0.5.1 空间拟态场：160×100 左白右黑 + 左侧密集黑细条纹 → 左深线 / 右亮线 / 条纹区 Alpha 淡化避让
        var cardFieldOK = false
        var cardFieldDetail = "build failed"
        do {
            let tw = 160
            let th = 100
            var testBuf = [UInt8](repeating: 255, count: tw * th * 4)
            for y in 0..<th {
                for x in 0..<tw {
                    var cr = 255, cg = 255, cb = 255
                    if x >= tw / 2 {
                        cr = 0x14; cg = 0x14; cb = 0x14
                    } else if x >= 46 && x <= 70 && y >= 30 && y <= 70 && (x % 4 < 2) {
                        cr = 0; cg = 0; cb = 0
                    }
                    let idx = (y * tw + x) * 4
                    testBuf[idx] = UInt8(cr)
                    testBuf[idx + 1] = UInt8(cg)
                    testBuf[idx + 2] = UInt8(cb)
                    testBuf[idx + 3] = 255
                }
            }
            let srgb = CGColorSpace(name: CGColorSpace.sRGB) ?? CGColorSpaceCreateDeviceRGB()
            if let provider = CGDataProvider(data: Data(testBuf) as CFData),
               let testImg = CGImage(
                width: tw,
                height: th,
                bitsPerComponent: 8,
                bitsPerPixel: 32,
                bytesPerRow: tw * 4,
                space: srgb,
                bitmapInfo: CGBitmapInfo(rawValue: CGImageAlphaInfo.premultipliedLast.rawValue),
                provider: provider,
                decode: nil,
                shouldInterpolate: false,
                intent: .defaultIntent
               ),
               let built = buildMimicField(from: testImg) {
                selftestCardFieldURL = built.pngDataURL
                let prefix = "data:image/png;base64,"
                let urlOK = built.pngDataURL.hasPrefix(prefix)
                let b64 = String(built.pngDataURL.dropFirst(prefix.count))
                let pngBytes = Data(base64Encoded: b64)?.count ?? 0
                let field = built.fieldCGImage
                let fw = field.width
                let fh = field.height
                var fbuf = [UInt8](repeating: 0, count: fw * fh * 4)
                var sampled = false
                fbuf.withUnsafeMutableBytes { raw in
                    guard let base = raw.baseAddress,
                          let ctx = CGContext(
                            data: base,
                            width: fw,
                            height: fh,
                            bitsPerComponent: 8,
                            bytesPerRow: fw * 4,
                            space: CGColorSpaceCreateDeviceRGB(),
                            bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue
                          ) else { return }
                    ctx.draw(field, in: CGRect(x: 0, y: 0, width: CGFloat(fw), height: CGFloat(fh)))
                    sampled = true
                }
                if sampled {
                    func pixel(_ x: Int, _ y: Int) -> (r: Double, g: Double, b: Double, a: Double) {
                        let o = (y * fw + x) * 4
                        return (
                            Double(fbuf[o]) / 255.0,
                            Double(fbuf[o + 1]) / 255.0,
                            Double(fbuf[o + 2]) / 255.0,
                            Double(fbuf[o + 3]) / 255.0
                        )
                    }
                    func lineLum(_ p: (r: Double, g: Double, b: Double, a: Double)) -> Double {
                        guard p.a > 0.001 else { return 0.0 }
                        let ur = p.r / p.a
                        let ug = p.g / p.a
                        let ub = p.b / p.a
                        return 0.2126 * ur + 0.7152 * ug + 0.0722 * ub
                    }
                    let leftBlank = pixel(15, 50)
                    let rightBlank = pixel(140, 50)
                    let stripePx = pixel(58, 50)
                    let leftLum = lineLum(leftBlank)
                    let rightLum = lineLum(rightBlank)
                    cardFieldOK = urlOK
                        && pngBytes > 100
                        && leftLum < 0.35
                        && rightLum > 0.60
                        && stripePx.a < leftBlank.a
                    cardFieldDetail = "url=\(urlOK) bytes=\(pngBytes) leftLum=\(String(format: "%.3f", leftLum)) rightLum=\(String(format: "%.3f", rightLum)) stripeA=\(String(format: "%.3f", stripePx.a)) blankA=\(String(format: "%.3f", leftBlank.a))"
                } else {
                    cardFieldDetail = "field sampling failed"
                }
            }
        }
        selftestRecord("mimic.cardFieldSplit", cardFieldOK, cardFieldDetail)

        // 中英文双语切换：分别切到中文 / English 验证 isEnglishUI 与 L，再还原 languageMode
        let savedLanguageMode = languageMode
        languageMode = 1
        refreshEdgeDock()
        let zhTooltip = edgeDockView?.actionTooltips.count == 7 ? (edgeDockView?.actionTooltips[2] ?? "") : ""
        let zhUI = !isEnglishUI() && L("线稿", "Sketch") == "线稿" && zhTooltip.contains("静音")
        languageMode = 2
        refreshEdgeDock()
        let enTooltip = edgeDockView?.actionTooltips.count == 7 ? (edgeDockView?.actionTooltips[2] ?? "") : ""
        let enUI = isEnglishUI() && L("线稿", "Sketch") == "Sketch" && enTooltip.lowercased().contains("mute")
        languageMode = savedLanguageMode
        refreshEdgeDock()
        selftestRecord("i18n.switch", zhUI && enUI, "zh=\(zhUI) en=\(enUI)")

        // 智能聚焦：默认开关、切换与真实比例自适应（纯计算方法，不依赖窗口实际 resize）
        selftestRecord("smartFocus.default", smartFocus == true && autoFitAspect == true, "smartFocus=\(smartFocus) autoFitAspect=\(autoFitAspect)")
        let savedSmartFocus = smartFocus
        let savedAutoFitAspect = autoFitAspect
        setSmartFocus(false, announce: false)
        let focusOffOK = smartFocus == false
        setSmartFocus(true, announce: false)
        let focusOnOK = smartFocus == true
        setAutoFitAspect(false, announce: false)
        let fitOffOK = autoFitAspect == false
        setAutoFitAspect(true, announce: false)
        let fitOnOK = autoFitAspect == true
        if smartFocus != savedSmartFocus { setSmartFocus(savedSmartFocus, announce: false) }
        if autoFitAspect != savedAutoFitAspect { setAutoFitAspect(savedAutoFitAspect, announce: false) }
        selftestRecord("smartFocus.toggle", focusOffOK && focusOnOK && fitOffOK && fitOnOK, "focusOff=\(focusOffOK) focusOn=\(focusOnOK) fitOff=\(fitOffOK) fitOn=\(fitOnOK)")
        let visibleScreen = NSScreen.main?.visibleFrame ?? NSScreen.screens.first?.visibleFrame ?? NSRect(x: 0, y: 0, width: 1440, height: 900)
        let fitBase = NSRect(x: 200, y: 120, width: 520, height: 293)
        let fitAspects: [(CGFloat, String)] = [(16.0 / 9.0, "16:9"), (9.0 / 16.0, "9:16"), (21.0 / 9.0, "21:9")]
        var aspectFitOK = true
        var aspectFitDetail: [String] = []
        for (aspect, label) in fitAspects {
            let fitted = computeFittedFrame(current: fitBase, aspect: aspect, visibleScreen: visibleScreen)
            let ratio = fitted.height > 0 ? fitted.width / fitted.height : 0
            let error = abs(ratio - aspect)
            let inside = fitted.minX >= visibleScreen.minX - 0.5
                && fitted.maxX <= visibleScreen.maxX + 0.5
                && fitted.minY >= visibleScreen.minY - 0.5
                && fitted.maxY <= visibleScreen.maxY + 0.5
            if error >= 0.03 || !inside { aspectFitOK = false }
            aspectFitDetail.append("\(label)=\(Int(fitted.width))x\(Int(fitted.height)) err=\(String(format: "%.3f", error)) inside=\(inside)")
        }
        selftestRecord("smartFocus.aspectFit", aspectFitOK, aspectFitDetail.joined(separator: " "))

        // 场景模式：默认尺寸比例、默认参数与各场景独立记忆
        let savedSceneMode = sceneMode
        let savedSceneOpacity = opacity
        let savedSceneDisplay = displayMode
        let savedSceneFrame = window.frame
        selftestSceneFrames = [:]
        selftestSceneOpacity = [:]
        selftestSceneDisplayMode = [:]
        setSceneMode(.shortVideo, announce: false)
        let shortFrame = window.frame
        let shortOpacity = opacity
        let shortDisplay = displayMode
        setSceneMode(.video, announce: false)
        let videoFrame = window.frame
        let videoOpacity = opacity
        let videoDisplay = displayMode
        setSceneMode(.novel, announce: false)
        let novelOpacity = opacity
        let novelDisplay = displayMode
        setSceneMode(.news, announce: false)
        let newsFrame = window.frame
        let newsOpacity = opacity
        let newsDisplay = displayMode
        setSceneMode(.video, announce: false)
        setOpacity(0.70, quiet: true)
        setDisplayMode(0, announce: false)
        let changedVideoOpacity = opacity
        let changedVideoDisplay = displayMode
        setSceneMode(.shortVideo, announce: false)
        setSceneMode(.video, announce: false)
        let sceneMemoryRestored = abs(opacity - changedVideoOpacity) < 0.0001 && displayMode == changedVideoDisplay
        let defaultSizesOK = SceneMode.shortVideo.defaultSize == CGSize(width: 380, height: 644)
            && SceneMode.video.defaultSize == CGSize(width: 520, height: 293)
            && SceneMode.novel.defaultSize == CGSize(width: 420, height: 260)
            && SceneMode.news.defaultSize == CGSize(width: 460, height: 520)
        let sizeRatioOK = videoFrame.width > videoFrame.height && shortFrame.height > shortFrame.width && defaultSizesOK
        let sceneParamsOK = abs(shortOpacity - 0.25) < 0.0001 && shortDisplay == 1
            && abs(videoOpacity - 0.35) < 0.0001 && videoDisplay == 2
            && abs(novelOpacity - 0.55) < 0.0001 && novelDisplay == 0
            && abs(newsOpacity - 0.45) < 0.0001 && newsDisplay == 0
            && newsFrame.width > 0 && newsFrame.height > 0
        setSceneMode(.shortVideo, announce: false)
        selftestRecord("sceneMode.switch", sizeRatioOK && sceneParamsOK && sceneMemoryRestored, "size=\(sizeRatioOK) params=\(sceneParamsOK) memory=\(sceneMemoryRestored)")
        sceneMode = savedSceneMode
        opacity = savedSceneOpacity
        displayMode = savedSceneDisplay
        window.setFrame(savedSceneFrame, display: false)
        positionEdgeDock()
        applyGhost()
        applyClickThrough()
        applyAlpha()
        updateMenuStates()
        selftestSceneFrames = [:]
        selftestSceneOpacity = [:]
        selftestSceneDisplayMode = [:]

        // 透明度钳制与窗口 alpha 语义
        let savedOpacity = opacity
        let savedNotice = showingNotice
        showingNotice = false
        setOpacity(0.3, quiet: true)
        let alphaOK = abs(opacity - 0.3) < 0.0001 && abs(window.alphaValue - 0.3) < 0.0001
        setOpacity(0.01, quiet: true)
        let minOK = abs(opacity - 0.05) < 0.0001
        setOpacity(9.0, quiet: true)
        let maxOK = abs(opacity - 1.0) < 0.0001
        showingNotice = true
        applyAlpha()
        let noticeOK = abs(window.alphaValue - kNoticeAlpha) < 0.0001
        selftestRecord("opacity.clamp", alphaOK && minOK && maxOK && noticeOK, "alpha=\(alphaOK) min=\(minOK) max=\(maxOK) notice=\(noticeOK)")
        showingNotice = savedNotice
        opacity = savedOpacity
        applyAlpha()
        saveState()

        // 新闻定时刷新状态切换（自检模式下不真正启动 Timer）
        let savedNewsInterval = newsRefreshInterval
        setNewsRefreshInterval(60, announce: false)
        let newsOnOK = newsRefreshInterval == 60
        setNewsRefreshInterval(0, announce: false)
        let newsOffOK = newsRefreshInterval == 0 && newsAutoRefreshTimer == nil
        selftestRecord("news.autoRefresh", newsOnOK && newsOffOK, "on=\(newsOnOK) off=\(newsOffOK)")
        newsRefreshInterval = savedNewsInterval

        // 本地小说编码自动识别：UTF-8 与 GB18030 样本都必须无乱码
        let novelSample = "第一章 摸鱼测试\n这是一段中文小说，包含标点符号。"
        let utf8Sample = novelSample.data(using: .utf8) ?? Data()
        let gb18030Encoding = String.Encoding(rawValue: CFStringConvertEncodingToNSStringEncoding(CFStringEncoding(CFStringEncodings.GB_18030_2000.rawValue)))
        let gb18030Sample = novelSample.data(using: gb18030Encoding) ?? Data()
        let utf8DecodedOK = decodeNovelData(utf8Sample) == novelSample
        let gbDecodedOK = !gb18030Sample.isEmpty && decodeNovelData(gb18030Sample) == novelSample
        selftestRecord("novel.decode", utf8DecodedOK && gbDecodedOK, "utf8=\(utf8DecodedOK) gb18030=\(gbDecodedOK)")

        // 链接抽取
        let sample = "7.53 复制打开抖音，看看【某人的作品】 https://v.douyin.com/AbCdEf/ 复制此链接，打开Dou音搜索，直接观看视频！"
        let extracted = extractFirstURL(from: sample)?.absoluteString ?? "nil"
        selftestRecord("url.extract.douyin", extracted == "https://v.douyin.com/AbCdEf/", extracted)
        let direct = extractFirstURL(from: "https://www.douyin.com/")?.absoluteString ?? "nil"
        selftestRecord("url.extract.direct", direct == "https://www.douyin.com/", direct)
        selftestRecord("url.extract.none", extractFirstURL(from: "没有链接的一段文字") == nil, "")

        // 热键注册
        selftestRecord("hotkey.handler", hotKeyHandlerStatus == noErr, "\(hotKeyHandlerStatus)")
        for (name, status) in hotKeyStatus {
            let ok = status == noErr || status == OSStatus(-9878) // -9878: 已被其他实例占用
            selftestRecord("hotkey.\(name)", ok, "\(status)")
        }
        let requiredHotKeys = ["showHide", "clickThrough", "opacityDown", "opacityUp", "clipboard", "mute", "ghost", "loginMode", "playPause", "prevItem", "nextItem", "scene1", "scene2", "scene3", "scene4", "smartFocus", "mimicSample"]
        let recordedHotKeyNames = Set(hotKeyStatus.map { $0.name })
        let allHotKeysPresent = requiredHotKeys.allSatisfy { recordedHotKeyNames.contains($0) }
        let allHotKeysOK = hotKeyStatus.allSatisfy { $0.status == noErr || $0.status == OSStatus(-9878) }
        selftestRecord("hotkey.required", allHotKeysPresent && allHotKeysOK, "present=\(allHotKeysPresent) ok=\(allHotKeysOK)")

        // 窗口放到屏幕外，加载首页后截图
        let frame = defaultFrame()
        window.setFrame(NSRect(x: -4000, y: -4000, width: frame.width, height: frame.height), display: false)
        window.orderFrontRegardless()
        positionEdgeDock()
        syncEdgeDockVisibility()
        showStartPage()

        let fallback = DispatchWorkItem { [weak self] in
            guard let self = self, !self.selftestSnapshotStarted else { return }
            self.selftestRecord("webview.load", false, "timeout waiting for start page")
            self.selftestSnapshotNow()
        }
        selftestFallbackWork = fallback
        DispatchQueue.main.asyncAfter(deadline: .now() + 8.0, execute: fallback)
    }

    func selftestSnapshotNow() {
        guard selftest, !selftestSnapshotStarted else { return }
        selftestSnapshotStarted = true
        selftestFallbackWork?.cancel()
        selftestRecord("webview.load", true, webView.url?.absoluteString ?? "")
        let finalMuted = muted ? "true" : "false"
        let audioTestJS = """
        (function () {
          try {
            if (typeof window.__stealthApplyMute !== 'function') return JSON.stringify({ ok: false, reason: 'applyMute missing' });
            if (typeof window.__stealthCollectMedia !== 'function') return JSON.stringify({ ok: false, reason: 'collect missing' });
            var v = document.createElement('video');
            v.volume = 0;
            document.body.appendChild(v);
            window.__stealthApplyMute(true);
            var mutedOK = v.muted === true;
            window.__stealthApplyMute(false);
            var unmutedOK = v.muted === false && v.volume > 0;
            v.muted = true;
            v.dispatchEvent(new Event('volumechange'));
            var relockOK = v.muted === false;
            v.volume = 0.5;
            v.dispatchEvent(new Event('volumechange'));
            var userVolumeOK = Math.abs(v.volume - 0.5) < 0.001 && v.muted === false;
            window.__stealthApplyMute(true);
            v.muted = false;
            v.dispatchEvent(new Event('volumechange'));
            var stealthLockOK = v.muted === true;
            if (v.parentNode) v.parentNode.removeChild(v);
            window.__stealthApplyMute(\(finalMuted));
            return JSON.stringify({
              ok: mutedOK && unmutedOK && relockOK && userVolumeOK && stealthLockOK,
              muted: mutedOK,
              unmuted: unmutedOK,
              relock: relockOK,
              userVolume: userVolumeOK,
              stealthLock: stealthLockOK
            });
          } catch (e) {
            return JSON.stringify({ ok: false, reason: String(e) });
          }
        })()
        """
        webView.evaluateJavaScript(audioTestJS) { [weak self] result, error in
            DispatchQueue.main.async {
                var audioOK = false
                var audioDetail = error?.localizedDescription ?? "nil"
                if let json = result as? String, let data = json.data(using: .utf8),
                   let dict = (try? JSONSerialization.jsonObject(with: data)) as? [String: Any] {
                    audioOK = (dict["ok"] as? Bool) == true || ((dict["ok"] as? NSNumber)?.boolValue ?? false)
                    audioDetail = "muted=\(dict["muted"] ?? "?") unmuted=\(dict["unmuted"] ?? "?") relock=\(dict["relock"] ?? "?") userVolume=\(dict["userVolume"] ?? "?") stealthLock=\(dict["stealthLock"] ?? "?") reason=\(dict["reason"] ?? "")"
                }
                self?.selftestRecord("mute.runtimeSync", audioOK, audioDetail)
                self?.selftestStartGhostCheck()
            }
        }
    }

    func selftestStartGhostCheck() {
        // 在首页上强行打开一次线稿滤镜，验证网页内容层的魔术布链路真的生效。
        webView.evaluateJavaScript("window.__stealthGhost ? window.__stealthGhost(true, 0.07) : 'missing'") { [weak self] result, error in
            DispatchQueue.main.async {
                let value = (result as? Bool) == true || (result as? String) == "true"
                self?.selftestRecord("ghost.web", value, error?.localizedDescription ?? "\(result ?? "nil")")
                // 三通道 RGB 拟态滤镜注入验证：window.__stealthGhost(mode, r, scene, g, b)
                let mimicJS = """
                (function () {
                  try {
                    if (!window.__stealthGhost) return JSON.stringify({ ok: false, reason: 'missing' });
                    var ret = window.__stealthGhost(1, 0.2, 1, 0.4, 0.8);
                    var svg = document.getElementById('stealth-ghost-svg');
                    var matrices = svg ? svg.querySelectorAll('feColorMatrix') : [];
                    var last = matrices.length ? (matrices[matrices.length - 1].getAttribute('values') || '') : '';
                    var ok = !!svg && matrices.length >= 2
                      && last.indexOf('0.200') !== -1
                      && last.indexOf('0.400') !== -1
                      && last.indexOf('0.800') !== -1;
                    window.__stealthGhost(1, 0.07, 1, 0.07, 0.07);
                    return JSON.stringify({ ok: ok, ret: String(ret), values: last, rgb: window.__stealthGhostRgb || '' });
                  } catch (e) {
                    return JSON.stringify({ ok: false, reason: String(e) });
                  }
                })()
                """
                self?.webView.evaluateJavaScript(mimicJS) { [weak self] result2, error2 in
                    DispatchQueue.main.async {
                        var ok = false
                        var detail = error2?.localizedDescription ?? "\(result2 ?? "nil")"
                        if let json = result2 as? String, let data = json.data(using: .utf8),
                           let dict = (try? JSONSerialization.jsonObject(with: data)) as? [String: Any] {
                            ok = (dict["ok"] as? Bool) == true || ((dict["ok"] as? NSNumber)?.boolValue ?? false)
                            detail = "ret=\(dict["ret"] ?? "?") rgb=\(dict["rgb"] ?? "?") values=\(dict["values"] ?? "?") reason=\(dict["reason"] ?? "")"
                        }
                        self?.selftestRecord("mimic.svgApply", ok, detail)
                        let fieldLiteral = self?.jsonLiteral(self?.selftestCardFieldURL ?? "") ?? "\"\""
                        let cardJS = """
                        (function () {
                          try {
                            if (!window.__stealthGhost) return JSON.stringify({ ok: false, reason: 'missing' });
                            var ret = window.__stealthGhost(1, 0.2, 1, 0.2, 0.2, \(fieldLiteral));
                            var filter = document.getElementById('stealth-ghost-filter');
                            var feImage = filter ? filter.querySelector('feImage') : null;
                            var feComposite = filter ? filter.querySelector('feComposite') : null;
                            var ok = (ret === true) && !!feImage && !!feComposite;
                            window.__stealthGhost(1, 0.07, 1, 0.07, 0.07);
                            return JSON.stringify({ ok: ok, ret: String(ret), feImage: !!feImage, feComposite: !!feComposite });
                          } catch (e) {
                            return JSON.stringify({ ok: false, reason: String(e) });
                          }
                        })()
                        """
                        self?.webView.evaluateJavaScript(cardJS) { [weak self] result3, error3 in
                            DispatchQueue.main.async {
                                var cardOK = false
                                var cardDetail = error3?.localizedDescription ?? "\(result3 ?? "nil")"
                                if let json = result3 as? String, let data = json.data(using: .utf8),
                                   let dict = (try? JSONSerialization.jsonObject(with: data)) as? [String: Any] {
                                    cardOK = (dict["ok"] as? Bool) == true || ((dict["ok"] as? NSNumber)?.boolValue ?? false)
                                    cardDetail = "ret=\(dict["ret"] ?? "?") feImage=\(dict["feImage"] ?? "?") feComposite=\(dict["feComposite"] ?? "?") reason=\(dict["reason"] ?? "")"
                                }
                                self?.selftestRecord("mimic.svgCardApply", cardOK, cardDetail)
                                DispatchQueue.main.asyncAfter(deadline: .now() + 0.7) {
                                    self?.takeSelftestSnapshot()
                                }
                            }
                        }
                    }
                }
            }
        }
    }

    func takeSelftestSnapshot() {
        let config = WKSnapshotConfiguration()
        webView.takeSnapshot(with: config) { [weak self] image, error in
            DispatchQueue.main.async {
                self?.finishSelftest(image: image, error: error)
            }
        }
    }

    func finishSelftest(image: NSImage?, error: Error?) {
        var snapshotInfo: [String: Any] = [:]
        if let image = image, let cgImage = image.cgImage(forProposedRect: nil, context: nil, hints: nil) {
            let width = cgImage.width
            let height = cgImage.height
            let bytesPerRow = width * 4
            var buffer = [UInt8](repeating: 0, count: height * bytesPerRow)
            if let context = CGContext(data: &buffer, width: width, height: height, bitsPerComponent: 8, bytesPerRow: bytesPerRow, space: CGColorSpaceCreateDeviceRGB(), bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue) {
                context.draw(cgImage, in: CGRect(x: 0, y: 0, width: width, height: height))
                var nonClear = 0
                var bright = 0
                for index in stride(from: 0, to: buffer.count, by: 4) {
                    let alpha = Int(buffer[index + 3])
                    if alpha > 8 { nonClear += 1 }
                    let luma = Int(buffer[index]) + Int(buffer[index + 1]) + Int(buffer[index + 2])
                    if luma > 300 && alpha > 200 { bright += 1 }
                }
                let total = width * height
                let coverage = total > 0 ? Double(nonClear) / Double(total) : 0
                let pngData = NSBitmapImageRep(cgImage: cgImage).representation(using: .png, properties: [:])
                var pngBytes = 0
                if let data = pngData {
                    pngBytes = data.count
                    do {
                        try FileManager.default.createDirectory(atPath: (selftestSnapshotPath as NSString).deletingLastPathComponent, withIntermediateDirectories: true)
                        try data.write(to: URL(fileURLWithPath: selftestSnapshotPath))
                    } catch {
                        log("snapshot write failed: \(error)")
                    }
                }
                snapshotInfo = ["path": selftestSnapshotPath, "width": width, "height": height, "bytes": pngBytes, "nonClear": coverage, "bright": bright]
                selftestRecord("snapshot.rendered", pngBytes > 3000, "\(pngBytes) bytes, \(width)x\(height)")
                selftestRecord("snapshot.coverage", coverage > 0.02, String(format: "nonClear=%.3f bright=%d", coverage, bright))
            } else {
                selftestRecord("snapshot.rendered", false, "CGContext failed")
            }
        } else {
            selftestRecord("snapshot.rendered", false, error?.localizedDescription ?? "no image")
        }

        let ok = selftestChecks.allSatisfy { ($0["ok"] as? Bool) == true }
        let report: [String: Any] = [
            "ok": ok,
            "checks": selftestChecks,
            "snapshot": snapshotInfo,
            "hotkeys": hotKeyStatus.map { ["name": $0.name, "status": Int($0.status)] },
            "window": ["frame": NSStringFromRect(window.frame), "alpha": Double(window.alphaValue), "level": Int(window.level.rawValue)],
            "edgeDock": ["side": edgeDockSide, "expanded": edgeDockExpanded, "frame": edgeDockPanel.map { NSStringFromRect($0.frame) } ?? "nil"],
            "timestamp": ISO8601DateFormatter().string(from: Date())
        ]
        if let data = try? JSONSerialization.data(withJSONObject: report, options: [.prettyPrinted, .sortedKeys]) {
            try? data.write(to: URL(fileURLWithPath: selftestReportPath))
        }
        for check in selftestChecks {
            let passed = (check["ok"] as? Bool) == true
            log("\(passed ? "PASS" : "FAIL") \(check["name"] ?? "?") \(check["detail"] ?? "")")
        }
        log("SELFTEST \(ok ? "PASS" : "FAIL") report=\(selftestReportPath) snapshot=\(selftestSnapshotPath)")
        exit(ok ? 0 : 1)
    }
}

// MARK: - 入口

let app = NSApplication.shared
let delegate = AppDelegate()
app.delegate = delegate
app.setActivationPolicy(.accessory)
app.run()

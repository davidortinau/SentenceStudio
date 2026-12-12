import XCTest

// Runtime .27 draws each iOS segmented Picker as a segmented control keyed by the
// picker key, with one button per segment (R4-3). Each segment must be reachable.
// Attaches to the running signed-in Debug app; each picker returns to its value.
final class NativeSettingsSegmentedPickerUITests: XCTestCase {
    private let app = XCUIApplication(bundleIdentifier: "com.simplyprofound.sentencestudio.native.debug")

    override func setUp() {
        super.setUp()
        continueAfterFailure = false
        app.activate()
    }

    func testEverySettingsSegmentIsReachable() {
        openSetting("native.settings.row.appearance")
        exercise("native.settings.mode", segments: 3)
        openSetting("native.settings.row.learning-mode")
        exercise("native.settings.learning-mode", segments: 2)
        openSetting("native.settings.row.voice-quiz")
        exercise("native.settings.quiz.direction", segments: 3)
    }

    private func openSetting(_ row: String) {
        let back = app.navigationBars.buttons["BackButton"]
        if back.exists { back.tap() }
        let item = app.buttons[row]
        XCTAssertTrue(item.waitForExistence(timeout: 10), "\(row) missing")
        item.tap()
    }

    private func exercise(_ key: String, segments: Int) {
        let control = app.segmentedControls[key]
        XCTAssertTrue(control.waitForExistence(timeout: 10), "\(key) segmented control missing")
        let buttons = control.buttons.allElementsBoundByIndex
        XCTAssertEqual(buttons.count, segments, "\(key) segment count")
        XCTAssertEqual(Set(buttons.map(\.label)).count, segments, "\(key) segment names")
        XCTAssertTrue(buttons.allSatisfy(\.isHittable), "\(key) segment not hittable")
        let original = buttons.first(where: \.isSelected)!.label
        let other = buttons.first { $0.label != original }!.label
        // A failed step ends the test at once, so put the saved value back in teardown too.
        addTeardownBlock { [self] in
            let segment = app.segmentedControls[key].buttons[original]
            guard segment.exists, !segment.isSelected else { return }
            _ = wait(segment, "isEnabled == true", timeout: 15)
            segment.tap()
            _ = wait(segment, "isSelected == true")
        }
        control.buttons[other].tap()
        XCTAssertTrue(wait(control.buttons[other], "isSelected == true"), "\(key): \(other) not selected")
        // Learning Mode saves at once and disables the picker while it saves.
        XCTAssertTrue(wait(control.buttons[original], "isEnabled == true", timeout: 15))
        control.buttons[original].tap()
        XCTAssertTrue(wait(control.buttons[original], "isSelected == true"), "\(key): \(original) not restored")
    }

    private func wait(_ element: XCUIElement, _ predicate: String, timeout: TimeInterval = 5) -> Bool {
        let expectation = XCTNSPredicateExpectation(predicate: NSPredicate(format: predicate), object: element)
        return XCTWaiter().wait(for: [expectation], timeout: timeout) == .completed
    }
}

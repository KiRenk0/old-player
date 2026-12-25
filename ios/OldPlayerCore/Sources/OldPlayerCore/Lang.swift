import Foundation

/// Global bilingual language toggle mirroring `Lang.cs` / `Lang.kt`.
public enum AppLang {
    private static let lock = NSLock()
    private static var _isEnglish: Bool = false

    public static var isEnglish: Bool {
        get {
            lock.lock()
            defer { lock.unlock() }
            return _isEnglish
        }
        set {
            lock.lock()
            _isEnglish = newValue
            lock.unlock()
        }
    }
}

/// Returns Chinese or English UI copy depending on `AppLang.isEnglish`.
@inline(__always)
public func Tr(_ zh: String, _ en: String) -> String {
    AppLang.isEnglish ? en : zh
}

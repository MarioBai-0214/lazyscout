# Security Policy

## Supported Versions

Only the latest release of **LazyScout** is actively supported with security updates.

| Version | Supported |
| :--- | :---: |
| `0.4.x` | ✅ |
| `< 0.4.0` | ❌ |

## Security & Privacy Model

LazyScout is designed with minimal privilege and full transparency:

- **Single-file source**: Core application logic lives in [`main.swift`](main.swift) with zero third-party dependencies.
- **Zero telemetry / zero background network calls**: The app does not include analytics, crash reporters, or auto-updaters. Network traffic occurs only when loading URLs explicitly entered by the user inside macOS `WKWebView`.
- **Zero sensitive macOS permissions**: Does not request Screen Recording, Accessibility, Microphone, Camera, or Contacts permissions. Global hotkeys use macOS Carbon `RegisterEventHotKey`.
- **Local storage only**: Preferences are stored locally via `UserDefaults`; website sessions use standard macOS `WKWebsiteDataStore.default()` and are never read or transmitted by the app.
- **Build verification**: Pre-built releases are ad-hoc signed (not Apple-notarized). Users who prefer not to run unsigned binaries can inspect the source and build locally in ~10 seconds using `./build_app.sh` with only the Xcode Command Line Tools.

## Reporting a Vulnerability

If you discover a security issue (for example, DOM/JS injection in local reader views, unintended data exposure, or unsafe file handling):

1. **Please do not open a public issue with exploit details** if it could affect other users.
2. Use GitHub's **Private Vulnerability Reporting** (under the repository's **Security → Advisories** tab) or open a minimal issue asking for a private contact channel.
3. Include macOS version, LazyScout version, and clear reproduction steps.

Confirmed security fixes will be prioritized and published in the next patch release.

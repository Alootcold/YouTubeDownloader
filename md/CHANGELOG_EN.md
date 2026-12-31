# Changelog

## v2.1.0 Chinese New Year Special Edition (2027-01-01)

> Happy New Year. May every video you want to keep stay safely on your own hard drive.

### Special Content

- Sample: a limited Chinese New Year easter egg
- Sample: festive colors and icons
- Sample: a holiday-specific notice

---

## v2.1.0 (2027-01-01)

> Happy New Year. May every video you want to keep stay safely on your own hard drive.

### New Features
- The in-app name is now "VideoKeep"
- Added "Sign in with Cookies" to Settings: import a cookies.txt exported from your browser, and parsing and downloading pick it up automatically, so you can reach content that requires a signed-in session
- The built-in Deno runtime is now wired into yt-dlp, fixing failed parses caused by YouTube's signature challenge
- Added a yt-dlp version check in Settings, with a matching notice on the workbench page, and the option to update one engine or all of them at once
- Sidebar icons now animate on press, with the gear using a built-in rotation

### Interface
- The title bar now uses Mica, with the content extending into it and the system button colors matched to the app
- The sidebar is now a compact icon rail, with main features and preferences in separate groups
- The Workbench, Tasks, Library, Tools, Settings, and About pages have been rearranged
- The task list now uses a dense row layout that shows progress, speed, and path together, instead of a card per item
- New rounded download icon

### Improvements
- Upgraded to .NET 9 and Windows App SDK 2.7.2
- ffmpeg, ffprobe, and Deno now ship with the app, so nothing extra has to be downloaded; yt-dlp is still updated online
- Engine version detection now runs on a background thread and no longer blocks the interface
- Page transitions are driven by a timer instead of native animation objects

### Bug Fixes
- Fixed the app failing to start after packaging (0x80070032)
- Fixed the quality dropdown showing blank after a parse
- Fixed the Download and Cancel buttons staying greyed out after a parse
- Fixed an exception flood and crash caused by refreshing download progress from a background thread
- Fixed duplicate dialogs and cancellation errors during engine updates
- Fixed sidebar animations breaking after repeated clicks
- Fixed the update notice on the workbench page and the state in Settings going out of sync

---

## v2.0.0 (2026-03-27)

### New Features
- Version update to 2.0.0
- Application name updated with a "New Version" suffix

### Improvements
- Optimized the user interface
- Improved download stability
- Enhanced overall performance

### Bug Fixes
- Fixed various stability issues

---

## v1.0.0 (Initial Release)

### Core Features
- YouTube video link parsing
- Multiple quality options (360p, 480p, 720p, 1080p, best)
- Video and audio merging (built-in ffmpeg)
- Real-time download progress display
- Download history management
- Settings page
- About page

### UI Features
- Modern WinUI 3 design
- Sidebar navigation (NavigationView)
- Video details on the home page
- Download list management
- Download history records

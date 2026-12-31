# Release Notes

## Version 2.1.0

**Release Date:** January 1, 2027

### New Features
- App renamed to "VideoKeep"
- Import a cookies.txt to sign in, so you can download content that requires a session
- The built-in Deno runtime is now wired into yt-dlp, fixing failed parses caused by YouTube's signature challenge
- yt-dlp version check in Settings, with a matching notice on the workbench page
- Sidebar icons now animate on press

### Interface
- Mica title bar with the content extending into it
- Sidebar is now a compact icon rail
- Workbench, Tasks, Library, Tools, Settings, and About pages redesigned
- Task list uses a dense row layout showing progress, speed, and path together
- New rounded app icon

### Improvements
- Upgraded to .NET 9 and Windows App SDK 2.7.2
- ffmpeg, ffprobe, and Deno ship with the app; only yt-dlp is updated online
- Engine version detection no longer blocks the interface
- Page transitions are driven by a timer instead of native animation objects

### Bug Fixes
- Fixed the app failing to start after packaging (0x80070032)
- Fixed the quality dropdown showing blank after a parse
- Fixed the Download and Cancel buttons staying greyed out after a parse
- Fixed an exception flood and crash caused by refreshing download progress from a background thread
- Fixed duplicate dialogs and cancellation errors during engine updates
- Fixed sidebar animations breaking after repeated clicks

---

## Version 2.0.0

**Release Date:** March 27, 2026

### New Features
- Version update to 2.0.0
- Application renamed to "YouTube Downloader (New Version)"

### Improvements
- Optimized user interface
- Improved download stability
- Enhanced overall performance

### Bug Fixes
- Fixed various stability issues

---

## Version 1.0.0 (Initial Release)

**Release Date:** 2026

### Core Features
- YouTube video URL parsing
- Multiple quality selection (360p, 480p, 720p, 1080p, best)
- Video/audio merging with built-in ffmpeg
- Real-time download progress display
- Download history management
- Settings page
- About page

### UI Features
- Modern WinUI 3 design
- Sidebar navigation (NavigationView)
- Home page with video information display
- Download list management
- Download history records

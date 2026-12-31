# VideoKeep 产品说明

## 定位

Windows 桌面端 YouTube 视频下载工具（WinUI 3）。解析、下载、转码全部在本机完成。

## 功能范围

| 模块 | 说明 |
|---|---|
| 工作台 | 粘贴链接 → 解析视频信息 → 选择画质 → 下载 |
| 任务 | 进行中的下载、暂停/取消、实时进度与速度 |
| 媒体库 | 历史下载记录，可打开文件或定位所在目录 |
| 工具箱 | 媒体信息查看、格式转换、脚本运行 |
| 偏好 | 保存位置、转换输出位置、登录 Cookies、引擎版本与更新 |

## 本次变更：登录 Cookies

未登录时 YouTube 会对解析请求返回 `Sign in to confirm you're not a bot` 校验页，解析与下载都会失败。
在「偏好 → 登录 Cookies」导入 Netscape 格式的 `cookies.txt` 后，yt-dlp 的解析与下载命令会自动带上 `--cookies`。

- **入口**：偏好 → 登录 Cookies → 导入
- **存储**：复制到 `%LOCALAPPDATA%\YouTubeDownloader\cookies.txt`，原文件可随时移动或删除
- **生效范围**：只读取本机该文件，不上传、不外发；清除后立即不再使用
- **非目标**：不做多 cookie 文件管理，不做 cookie 内容预览，不做账号体系

## 非目标

- 不做账号体系、云同步、遥测
- 不在应用内托管或转存视频
- 不改动 yt-dlp / ffmpeg / Deno 的引擎分发方式

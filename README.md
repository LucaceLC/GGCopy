# GGCopy

[![macOS 13+](https://img.shields.io/badge/macOS-13.0%2B-black)](https://www.apple.com/macos/)
[![Swift 5.9](https://img.shields.io/badge/Swift-5.9-orange)](https://swift.org)
[![License: MIT](https://img.shields.io/badge/License-MIT-blue.svg)](LICENSE)

轻量级 macOS 截图 + 贴图工具,类似 Snipaste 的体验,原生 Swift 实现(无 WebView),Release 包约 750KB。

## 功能特性

- 📸 **智能截图** — ScreenCaptureKit 驱动,支持拖拽选区、自动窗口识别、放大镜取色、方向键微调
- 📌 **贴图浮窗** — 截图一键钉到桌面,多贴图层叠、透明度调节、滚轮/触控板缩放、鼠标穿透
- ✏️ **原地标注** — 9 种工具(矩形/椭圆/箭头/直线/画笔/马赛克/文字/序号/高亮),16 色盘,4 档粗细,完整撤销重做
- 🔍 **离线 OCR** — Apple Vision 驱动,中英双语识别,识别结果弹窗可编辑,⌘A/⌘C/⌘X/⌘V 全支持
- 🔄 **贴图历史浏览** — Snipaste 式:按截图键 → ←/→ 切换历史贴图(最多 30 张),Enter 固定
- ⌨️ **稳定全局热键** — Carbon `RegisterEventHotKey`,MacBook `fn+F1` 等功能键可靠触发
- 🔒 **隐私友好** — OCR 完全离线,无遥测,无网络请求

## 安装

### 方式一:从 Release 下载(推荐)

前往 [Releases](https://github.com/LucaceLC/GGCopy/releases) 下载最新 `GGCopy-x.x.x-macos-x64.pkg` 并安装(当前提供 Intel x64 包,Apple Silicon 可通过 Rosetta 运行;后续可补 arm64 包)。未做 Developer ID 公证,首次打开如被 Gatekeeper 拦截,请在系统设置中允许。

首次使用需授权「屏幕录制」权限(系统会自动弹窗引导)。

### 方式二:从源码构建

```bash
git clone https://github.com/LucaceLC/GGCopy.git
cd GGCopy
bash scripts/install.sh   # 构建 + 签名 + 安装到 /Applications
```

需要 Xcode 15+ 和 Swift 5.9+。详见 [docs/BUILD.md](docs/BUILD.md)。

## 快捷键

| 操作 | 默认快捷键 | 说明 |
|---|---|---|
| 截图 | `⇧⌘A` 或 `fn+F1` | 拉选区 → Enter 复制 / ⌘S 保存 / 点贴图钉出 |
| 贴图(剪贴板/上次截图) | `⇧⌘P` | |
| 显隐贴图透明度 | `⇧⌘H` | 所有贴图 100% ↔ 30% |
| 快速保存 | `⌃⌘S` | 上次截图另存为文件 |
| 进入贴图编辑 | `空格`(选中贴图时) | 两行工具栏,原地标注 |
| 完成/取消编辑 | `空格` / `Esc` | 完成烘焙进图,取消回滚 |
| 撤销 / 重做 | `⌘Z` / `⇧⌘Z` | 编辑态生效 |
| 关闭贴图 | `双击` 或 `Esc` | 非编辑态 |
| 贴图缩放 | 滚轮 / 双指捏合 | 捏合以中心缩放,双指双击重置 100% |
| OCR 提取文字 | 工具栏 🔍 图标 | 或贴图右键菜单 → OCR 提取文字 |
| 贴图历史浏览 | 截图键 → `←` / `→` | 未拉选区时生效,Enter 固定 |

快捷键可在 GGCopy 设置中自定义。

## Windows 版

Windows 端已实现,功能与 macOS 对齐(截图 / 9 种标注 / 贴图 / 原地编辑 / 贴图历史浏览 / 离线 OCR / 历史记录 / 设置 / 托盘),纯 .NET 8 WinForms + GDI+,无第三方依赖。

详见 [`windows/README.md`](windows/README.md)。

```powershell
cd windows
powershell -ExecutionPolicy Bypass -File build.ps1 -Publish   # -> publish\win-x64\GGCopy.exe(自包含单文件)
```
## 开发

```bash
swift test --package-path .    # 单元测试(14 项)
bash scripts/build-app.sh      # 打包 .app
```

模块结构、构建签名策略、已知坑、发布流程 → [docs/BUILD.md](docs/BUILD.md)
贴图编辑器架构与踩坑记录 → [docs/FEATURE_PIN_EDITOR.md](docs/FEATURE_PIN_EDITOR.md)

## Roadmap

- [ ] README 截图与 GIF 演示
- [ ] AppIcon
- [ ] GitHub Actions CI
- [x] Windows 端 → [windows/README.md](windows/README.md)（.NET 8 / WinForms，功能与 mac 对齐）

## License

[MIT](LICENSE)

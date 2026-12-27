# GGCopy 构建与发布指南

> 面向新 session / 新贡献者:从零构建、安装、调试、发布 Release 的完整路径。

## 1. 环境要求

| 依赖 | 版本 | 说明 |
|---|---|---|
| macOS | 13.0+ (` Ventura`) | 运行环境要求;构建机需 Xcode 15+ |
| Swift | 5.9+ (`swift-tools-version:5.9`) | `swift --version` 检查 |
| Xcode | 15+ | 提供 ScreenCaptureKit / Vision SDK |
| 外部依赖 | 无 | 纯系统框架,SPM 零第三方依赖 |

## 2. 常用命令速查

```bash
# 单元测试(14 项,纯逻辑,不需要屏幕权限)
swift test --package-path .

# Debug 构建(本地跑)
swift build --package-path .

# Release 构建
swift build -c release --package-path .

# 打包 .app(debug / release)
bash scripts/build-app.sh            # -> build/GGCopy-debug.app
bash scripts/build-app.sh --release  # -> build/GGCopy.app

# 一键构建+签名+安装到 /Applications
bash scripts/install.sh

# 无 UI 回归测试(贴图编辑器全流程)
open -a /Applications/GGCopy.app --args --self-test-pin
tail -15 /tmp/ggcopy.log   # 最后一行应为 SELF-TEST PASS

# UI 快照(渲染两个工具栏到 PNG 供视觉 QA)
open -a /Applications/GGCopy.app --args --snapshot-ui
# 产出: /tmp/ggcopy-ui-propbar.png /tmp/ggcopy-ui-pintoolbar.png
```

## 3. 签名策略(重要,勿改)

`scripts/build-app.sh` 用 **ad-hoc 固定 identifier 签名**:

```
codesign -r='designated => identifier "cn.yoususu.ggcopy"' -s - ...
```

- 为什么:macOS TCC 屏幕录制权限按 code identity 记忆。改 identifier 会导致用户**重新授权**屏幕录制
- 修改 `BUNDLE_ID` 前,先确认用户知道要重新授权
- 不做 Developer ID 签名是因为没有付费开发者账号;分发到非本机时 Gatekeeper 会拦,用户需右键打开

## 4. 代码结构与模块边界

```
Sources/
├── GGCopyCore/          # 纯逻辑,无 AppKit,可单测
│   ├── Hotkey.swift     # 快捷键模型、解析、默认键、fn 键兼容
│   ├── Annotation.swift # 9 种工具模型、16 色盘、4 档粗细、撤销栈
│   ├── Selection.swift  # 选区几何、8 向手柄
│   └── Settings.swift   # settings.json 读写、v1→v2 快捷键迁移
└── GGCopy/              # AppKit UI 层
    ├── main.swift             # 入口,--capture/--self-test-pin 等参数分发
    ├── AppDelegate.swift      # 托盘菜单、热键编排、OCR 流程、贴图历史
    ├── ScreenCapturer.swift   # ScreenCaptureKit 全屏拼接+高分屏裁剪
    ├── HotkeyMonitor.swift    # Carbon RegisterEventHotKey(见 5.2 坑)
    ├── OverlayWindow.swift    # 全屏覆盖窗口(screenSaver 层级)
    ├── OverlayController.swift# 选区/工具/键盘状态机
    ├── OverlayViews.swift     # 截图工具栏(9 工具+OCR+贴图+保存+复制)
    ├── ToolPropertyBar.swift  # 二级属性栏(粗细/填充/颜色)
    ├── AnnotationRenderer.swift # 预览和导出共用的标注渲染
    ├── PinnedImageWindow.swift  # 贴图窗口(缩放/拖动/手势/键盘)
    ├── PinEditor.swift        # 贴图编辑工具栏(两行)
    ├── OCR.swift              # Vision 离线文字识别
    ├── OCRTextWindow.swift    # OCR 可编辑弹窗(300+字符,支持⌘A/C/X/V)
    ├── Clipboard.swift        # 图片/文本剪贴板 + HistoryStore
    ├── HistoryView.swift      # 历史记录面板
    ├── SettingsView.swift     # 设置窗口(纯代码,无 storyboard)
    ├── Notifier.swift         # 用户通知
    └── GGLog.swift            # /tmp/ggcopy.log 写入
Tests/GGCopyCoreTests/       # 14 个单测,只测 GGCopyCore
```

**边界规则:**
- 新逻辑优先放 `GGCopyCore`(可测);UI 交互放 `GGCopy`
- `GGCopyCore` 不得 import AppKit;需要颜色/图像时,把颜色存 RGB 三元组,在 UI 层转换

## 5. 已知坑与约定(踩过才懂)

### 5.1 贴图编辑器禁止子窗口
工具栏必须是 `PinnedImageWindow` 的**子视图**,不能做成独立 `NSWindow`。历史方案(独立 child window)在「完成/取消」时会触发 AppKit teardown `SIGSEGV`,多次复现,不要再改回去。

### 5.2 全局快捷键必须用 Carbon RegisterEventHotKey
`NSEvent.addGlobalMonitorForEvents` 在 MacBook 上**收不到 fn+F1** 等功能键(系统拦截后不转发)。且它需要 Input Monitoring 权限。`HotkeyMonitor.swift` 现用 Carbon API,Raycast/Alfred 同款方案,无额外权限需求。

### 5.3 SF Symbol 名要跑在 macOS 13 验证
比如 `pushpin` 在 macOS 13 不存在(SF Symbols 5 才有),返回 nil 后 NSButton 会渲染 accessibility 文本。用 `pin` 替代。加新图标前先跑:
```swift
print(NSImage(systemSymbolName: "name", accessibilityDescription: nil) != nil)
```

### 5.4 边框窗口默认不能超出屏幕
`NSWindow.setFrame` 会走 `constrainFrameRect` 把窗口夹回屏幕内。贴图需要超出屏幕(放大>100% 时),所以 `PinnedImageWindow.constrainFrameRect` 被重写为直接返回原 frame。普通窗口不要模仿这个行为。

### 5.5 截图时贴图必须可见
用户要求截图包含已贴图内容(Snipaste 行为)。`startCapture` 里不要 orderOut pins——它们被临时提到 `.screenSaver` 层级,ScreenCaptureKit 会拍到,截完恢复原层级。

### 5.6 浏览贴图历史的 frame 语义
历史记录条目 = `{image, 创建时的 frame}`。用户贴完后拖动/缩放**不影响**历史里的 frame。切换历史时,贴图位置大小跳回该条目记录的那一刻。用 `swapImageKeepFrame` + `setFrame(entry.frame)` 而不是 `replaceImage`(后者会按图片宽高比重算窗口大小,导致变形)。

### 5.7 触控板手势锚点
- 双指捏合(`magnify`)→ **以贴图中心**缩放,不用鼠标位置做锚点(会漂移)
- 双指双击(`smartMagnify`)→ 重置 100%
- 滚轮缩放保留鼠标锚点(和捏合行为分开)

### 5.8 OCR 走 Vision,零网络
`OCRExtractor.recognize` 用 `VNRecognizeTextRequest`,accurate 模式,`zh-Hans` + `en-US` 双语。300 字上限已放开,当前不截断。加新语言改 `recognitionLanguages` 数组。

### 5.9 isFlipped 与坐标系统
`PinContentView.isFlipped = true`(top-left 原点),和 `AnnotationRenderer` 的归一化坐标匹配。截图覆盖层也用 top-left desktop 坐标,但 `NSWindow.setFrame` 用 bottom-left screen 坐标——转换逻辑在 `AppDelegate.pin(image:at:)` 和 `PinnedImageWindow.init` 里,别乱。

### 5.10 菜单栏 app 没有 Edit 菜单
`OCRTextView.performKeyEquivalent` 自己拦截 ⌘A/⌘C/⌘X/⌘V,不走 responder chain 的菜单路由(accessory app 没有主菜单)。新加文本编辑控件时,如果需要快捷键,参考这个做法。

## 6. 发布 Release 流程

```bash
# 1. 确认测试通过
swift test --package-path .

# 2. 构建 + 安装(本机验证)
bash scripts/install.sh

# 3. 手动验收(见 INDEX.md 快捷键表 / docs/FEATURE_PIN_EDITOR.md 清单)
open -a /Applications/GGCopy.app

# 4. 打 tag
git tag -a v0.2.0 -m "Release v0.2.0"
git push origin v0.2.0

# 5. 构建 zip
cd build
zip -r GGCopy-v0.2.0.zip GGCopy.app
cd ..

# 6. 用 gh CLI 或网页上传 zip 到 Release
# https://github.com/LucaceLC/GGCopy/releases/new
```

**开源集市入驻要求对照:**
- ✅ 公开仓库
- ✅ LICENSE(MIT)
- ⏳ Release + 平台后缀安装包(如 `GGCopy-v0.2.0-macos-arm64.zip`)→ 待做
- ⏳ README.md(项目说明+截图)→ 待做
- ⏳ AppIcon.icns → 待做

## 7. 调试技巧

- **日志:** `tail -f /tmp/ggcopy.log` 实时观察,关键路径都有打点
- **崩溃:** `ls ~/Library/Logs/DiagnosticReports/GGCopy-*.ips` 找最近一次
- **权限问题:** `ScreenCapturer.hasPermission` 有日志,系统设置里给 GGCopy 勾屏幕录制
- **设置数据:** `cat ~/Library/Application Support/GGCopy/settings.json`
- **强制重置设置:** 删除上面 json,重启 app
- **UI 视觉 QA:** `--snapshot-ui` 参数渲染工具栏 PNG,对比设计稿
- **不触发权限的回归:** `--self-test-pin`,覆盖贴图编辑全流程(绘制→撤销→重做→完成→取消→关闭)

## 8. 待办(按优先级)

1. README.md(含截图、安装方法、快捷键表)
2. AppIcon.icns + Release 打包
3. GitHub Actions CI(跑 swift test + 构建 Release zip)
4. Windows 端(跨平台需要重新评估 SCKit 替代方案)

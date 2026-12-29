# GGCopy 项目索引（供下个 session 接手）

- **项目路径**：`/Users/shanyuefengcheng/Desktop/A_Work/GGCopy`
- **已安装位置**：`/Applications/GGCopy.app`（`cn.yoususu.ggcopy`，菜单栏工具 `LSUIElement`）
- **技术栈**：Swift 6 / AppKit / ScreenCaptureKit（macOS 13+），无 WebView，Release 约 750KB
- **日志**：`/tmp/ggcopy.log`；崩溃报告：`~/Library/Logs/DiagnosticReports/GGCopy-*.ips`
- **用户配置**：`~/Library/Application Support/GGCopy/settings.json`

## 快捷键与交互现状

| 功能 | 当前行为 |
|---|---|
| 全局快捷键 | `⇧⌘A` 截图，`⇧⌘P` 贴图，`⇧⌘H` 显隐贴图透明度，`⌃⌘S` 快速保存（支持 `fn+F1` 等，会剥离 fn 标志） |
| 截图覆盖层 | 拖拽选区 / 自动识窗 / 放大镜取色 / 方向键微调 / Esc 取消 / Enter·⌘C 复制 / ⌘S 保存 / 点「贴图」原位钉出 |
| 截图工具栏 | 浅灰白磨砂单行主栏；点 9 个图形工具会紧贴弹出二级属性栏（4 档粗细圆点、填充图标、16 色 2×8 色块，无文字标签） |
| 贴图浮窗 | 多贴图独立窗口自然层叠；非编辑态可拖动、边缘缩放、滚轮缩放、双击关闭、右键菜单 |
| 贴图编辑 | 选中贴图按**空格**原地展开双行编辑工具栏（嵌入同一窗口下方，避免子窗口销毁崩溃），支持撤销重做、完成烘焙、取消回滚 |
| 托盘图标 | 右上角菜单栏 `scissors` 模板图标（`squareLength`）；注意菜单栏右侧图标多时，宽菜单应用（如浏览器）可能会挤挡靠左图标，可按 `⌘` 拖动调整位置 |

## 模块索引

- `Sources/GGCopyCore/`：`Selection.swift`（选区与手柄几何）、`Hotkey.swift`（快捷键解析与默认键）、`Annotation.swift`（9 种工具、16 色盘、4 档粗细、撤销栈）、`Settings.swift`（持久化与 v1→v2 快捷键迁移）
- `Sources/GGCopy/`：
  - `AppDelegate.swift`：托盘、全局热键回调、截图/贴图/历史/设置编排、`--capture` / `--self-test-pin` / `--snapshot-ui` 调试入口
  - `ScreenCapturer.swift`：ScreenCaptureKit 全屏拼接与高分屏裁剪
  - `HotkeyMonitor.swift`：`NSEvent` 全局/本地键盘监听
  - `OverlayWindow.swift` / `OverlayController.swift` / `OverlayViews.swift` / `ToolPropertyBar.swift`：截图全屏覆盖层、选区、放大镜、主栏与二级属性栏
  - `PinnedImageWindow.swift` / `PinEditor.swift`：贴图浮窗、边缘缩放、同窗嵌入编辑栏与文字协调器
  - `AnnotationRenderer.swift`：预览与导出共用的标注渲染
  - `Clipboard.swift` / `HistoryView.swift` / `SettingsView.swift` / `Notifier.swift` / `GGLog.swift`
- `Tests/GGCopyCoreTests/`：核心逻辑与配置迁移单测（14 项）
- `docs/FEATURE_PIN_EDITOR.md`：贴图编辑器专项说明与已知坑

## 构建、安装与自检命令

```bash
cd /Users/shanyuefengcheng/Desktop/A_Work/GGCopy
swift test --package-path .                        # 单测（14 项）
bash scripts/install.sh                            # Release 编译 + 固定 identifier 签名 + 覆盖安装到 /Applications
open -a /Applications/GGCopy.app --args --self-test-pin   # 无权限依赖的贴图编辑回归（看 /tmp/ggcopy.log 末尾 PASS）
open -a /Applications/GGCopy.app                   # 正常启动
```

## Windows 端（已完成）

- **代码路径**：`windows/`（.NET 8 / WinForms / GDI+，无第三方依赖）
- **核心结构**（与 macOS 一一对应）：
  - `GGCopy.Core/`：`Selection.cs`、`Annotation.cs`、`Hotkey.cs`、`Settings.cs`、`HistoryStore.cs`、`GGLog.cs`（纯逻辑，可单测）
  - `GGCopy.WinForms/`：`GGCopyContext.cs`（对应 AppDelegate）、`OverlayForm.cs`+`OverlayViews.cs`（覆盖层）、`CaptureToolbar.cs`+`ToolPropertyBar.cs`（工具栏）、`PinnedImageForm.cs`+`PinContent.cs`+`PinEditToolbar.cs`（贴图与编辑器）、`AnnotationRenderer.cs`、`OcrEngine.cs`、`HistoryForm.cs`、`SettingsForm.cs`、`ScreenCapturer.cs`、`GlobalHotkeys.cs`
  - `GGCopy.Tests/`：18 项 xUnit（对应 mac 14 项 + 新增 HistoryStore/Palette/快捷键迁移）
- **平台替换**：ScreenCaptureKit → GDI `BitBlt`+DIB（PerMonitorV2 物理像素）；Carbon 热键 → `RegisterHotKey`；Vision OCR → `Windows.Media.Ocr`（离线中英）；`NSWindow` 贴图 → 无边框置顶 `Form`
- **默认快捷键**（Snipaste 惯例）：`F1` 截图 / `F3` 贴图 / `Ctrl+Shift+H` 透明度 / `Ctrl+Shift+S` 快速保存；空格编辑贴图、Esc 取消/关闭、`1-9` 选工具。旧版 `Ctrl+Shift+A/P` 通过 `hotkeySchema` 2→3 自动迁移
- **配置兼容**：`%APPDATA%\GGCopy\settings.json` 与 mac 的 `settings.json` **schema 完全一致**（camelCase、`cmd/alt/ctrl/shift`、`hotkeySchema` 迁移），可直接互相拷贝
- **日志**：`%LOCALAPPDATA%\GGCopy\ggcopy.log`

### 构建 / 发布 / 安装命令

```
cd windows
powershell -ExecutionPolicy Bypass -File build.ps1              # 测试 + Release 构建
powershell -ExecutionPolicy Bypass -File build.ps1 -Publish     # 自包含单文件 -> publish\win-x64\GGCopy.exe（~69MB，免装运行时）
powershell -ExecutionPolicy Bypass -File build.ps1 -Publish -FDD # 框架依赖 -> publish\win-x64-fd\GGCopy.exe（~25MB，需 .NET 8 Desktop Runtime）
powershell -ExecutionPolicy Bypass -File install.ps1            # 安装 + 桌面/开始菜单快捷方式 + 开机自启
powershell -ExecutionPolicy Bypass -File install.ps1 -Uninstall # 卸载（保留 %APPDATA%\GGCopy 配置与历史）
```

**已安装位置**：`%LOCALAPPDATA%\Programs\GGCopy\GGCopy.exe`
（当前用户级安装，**不需要管理员**；换 Windows 账户需重跑一次 `install.ps1`）

### Windows 端关键约束（踩坑记录）

1. **贴图编辑器禁止子窗口**（与 mac 同理）：工具栏是 `PinnedImageForm` 内的 `Control`，编辑时窗口向下扩大，完成/取消恢复 `preEditBounds`。全流程（空格→绘制→完成/取消）已验证零崩溃。
2. **右键取消必须在 `OnMouseDown` 处理**，不能用 `OnMouseClick`：WinForms 可能在 Form 已销毁后仍派发 Click → `ObjectDisposedException`。
3. **`SizeLabel` 用 `TextRenderer.MeasureText`**，不要 `CreateGraphics()`（控件销毁后抛异常）。
4. **托盘图标用嵌入 `.ico` 资源**（`GetManifestResourceStream`），不要 `Icon.FromHandle(bmp.GetHicon())`——源 bitmap 释放后句柄悬空导致 0xC0000005。
5. **PerMonitorV2 + 物理像素**：覆盖层尺寸 = 虚拟屏幕物理像素，选区→裁剪→导出 1:1 无缩放模糊。
6. **OCR 中文空格清理**：`Windows.Media.Ocr` 会在每个 CJK 字符间插空格，`TidyLine` 去除 CJK 之间的空格但保留英文词间距。
7. **`ImageFormat` 命名冲突**：`GGCopy.Core.ImageFormat`（PNG/JPEG/HEIC）与 `System.Drawing.Imaging.ImageFormat` 同名，UI 层用别名 `DrawingImageFormat` 或完全限定名区分。
8. **属性栏必须复用，不能只 Hide**：旧代码 `ShowPropBar` 只 `_propBar?.Hide()` 就 `new` 一个新的，每切一次工具泄漏一个控件，累积后布局递归 → **栈溢出 `0xC00000FD`**（用户实测「按住 F1 一段时间后崩溃」的根因）。现在同工具复用，不同工具先 `Dispose` 再建。
9. **布局要防重入**：`Bounds` 赋值会触发 `SizeChanged/LocationChanged`，可能走回布局函数。`LayoutChrome`/`LayoutPropBar` 用 `_inLayout` 标志 + 「值变了才赋值」双重保护。
10. **`Region` 是 GDI 句柄**：原来每次 `Paint` 都 `new Region(...)` 画暗区，拖拽时每帧泄漏一个句柄。实测 20 次截图 GDI 从 14 → 126，配额耗尽即崩。已改成填四个矩形。
11. **前景焦点要抢**：后台进程 `SetForegroundWindow` 会被系统拒绝，覆盖层收不到 Enter/Esc/方向键。`Foreground.Force` 用 `AttachThreadInput` 附着到前台线程输入队列后再切换。
12. **第二次启动要激活已有实例**：用命名 `EventWaitHandle`（`InstanceSignaler`，跨安装路径有效）通知首个实例打开设置，而不是静默退出——保证托盘永远只有一个图标。`CreateTray` 另有一次性别保护。
13. **`ToolTip` 也会泄漏原生窗口**：不要在 `OnMouseMove` 里 `new ToolTip`，复用并在 `Dispose(bool)` 里释放。
14. **贴图图标是纯黑**：`ToolIcons.DrawPin` 用 `RGB(24,24,24)`（对应 mac 的 `pin` SF Symbol），实测三通道相等、无偏色。

### Windows 端已验证清单（真实运行，非仅编译）

- 30 次「截图→选区→Esc」循环：零未处理异常
- 3000 次高速鼠标移动：零未处理异常
- 按住 F1 十秒（系统自动重复触发热键）：零未处理异常
- 27 次连续切换 9 种工具（属性栏反复创建/销毁）：零未处理异常
- 连续启动 4 次：进程数恒为 1，托盘恒为 1 个图标，每次均激活已有实例
- F1 截图 → Enter / 双击选区：剪贴板拿到像素精确图片（实测 800×600 / 900×650 / 1526×697）
- F3 贴图 → 空格进入编辑 → 绘制 → 空格完成烘焙：零崩溃（mac 上这是 SIGSEGV 高危路径）
- OCR：中英文均识别，CJK 空格清理生效（`测 试` → `测试`）
- 贴图图标墨色 RGB(26,26,26)，三通道相等

### Windows 端数据位置

| 内容 | 路径 |
|---|---|
| 日志 | `%LOCALAPPDATA%\GGCopy\ggcopy.log` |
| 设置 | `%APPDATA%\GGCopy\settings.json`（与 mac schema 一致） |
| 历史 | `%APPDATA%\GGCopy\History\*.png` + `history.json` |
| 安装 | `%LOCALAPPDATA%\Programs\GGCopy\GGCopy.exe` |
| 桌面快捷方式 | `%USERPROFILE%\Desktop\GGCopy.lnk` |

### Windows 端回归命令

```powershell
cd windows
powershell -ExecutionPolicy Bypass -File build.ps1              # 18 项单测 + Release 构建
dotnet run --project windows\tools\OcrProbe -- sample.png     # OCR 探针（原始 vs 清理后）
dotnet run --project windows\tools\IconQa -- ggcopy.ico qa.png # 图标 QA（各尺寸 + 墨色校验）
```

## 关键约束与待办

1. **签名策略**：`scripts/build-app.sh` 使用 `-r='designated => identifier "cn.yoususu.ggcopy"'`，重编安装不会丢失已授的「屏幕录制」TCC 权限。
2. **禁止子窗口工具栏**：贴图编辑栏必须嵌入 `PinnedImageWindow` 同一窗口内，不要改回独立 child `NSWindow`（会触发 AppKit teardown `SIGSEGV`）。
3. **后续可做**：GitHub 发布 Release（对照开源集市入驻规则需公开仓库 + 平台后缀安装包 + LICENSE，Windows 包用 `publish\win-x64\GGCopy.exe`）、补 mac 的 `AppIcon.icns`、按需把 16 色色块微调为竖排 2 列×8 行或继续打磨视觉。

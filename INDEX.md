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

## 关键约束与待办

1. **签名策略**：`scripts/build-app.sh` 使用 `-r='designated => identifier "cn.yoususu.ggcopy"'`，重编安装不会丢失已授的「屏幕录制」TCC 权限。
2. **禁止子窗口工具栏**：贴图编辑栏必须嵌入 `PinnedImageWindow` 同一窗口内，不要改回独立 child `NSWindow`（会触发 AppKit teardown `SIGSEGV`）。
3. **后续可做**：Windows 端实现、GitHub 建仓并发布 Release（对照开源集市入驻规则需公开仓库 + 平台后缀安装包 + LICENSE）、补 `AppIcon.icns`、按需把 16 色色块微调为竖排 2 列×8 行或继续打磨视觉。

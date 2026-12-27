# GGCopy 贴图编辑器（功能索引）

> 用途：供新 session 快速接管此功能。代码入口、交互契约、已知坑、验证命令。

## 一句话说明

贴图（Pin）是独立浮窗，按**空格**原地进入编辑态：贴图**保持可见**，工具栏**紧贴贴图下方**出现；在贴图上拖拽即可标注；完成烘焙进图 / 取消回滚；多个贴图自然层叠。

## 关键文件

| 文件 | 职责 |
|---|---|
| `Sources/GGCopy/PinnedImageWindow.swift` | 贴图窗口 + 内容视图（本功能主体） |
| `Sources/GGCopy/PinEditor.swift` | 编辑工具栏视图 `PinEditToolbar` + 文字提交协调器 |
| `Sources/GGCopy/AnnotationRenderer.swift` | 标注绘制（预览与导出共用） |
| `Sources/GGCopyCore/Annotation.swift` | `Annotation` 模型、`ToolKind`、`AnnotationColor.palette`（16色）、`StrokePreset`、`AnnotationHistory`（撤销/重做） |
| `Sources/GGCopy/AppDelegate.swift` | `pin(image:at:)` 入口、`--self-test-pin` 回归 |

## 架构决策（重要）

### 1) 工具栏嵌入同一个窗口，不做子窗口

历史方案：工具栏做成独立 `NSWindow` 子窗口 → 点击「完成」时销毁子窗口触发 `SIGSEGV`（`HIToolbox → CFNotification → objc release`，多次复现）。

当前方案：
- 编辑态时**扩大贴图窗口向下**：`newHeight = frame.height + toolbarHeight + 6`
- `PinContentView` 顶层 `isFlipped = true`；图像区 `imageRect = (0,0,原宽,原高)`，工具栏在 `y = imageRect.maxY + 6`
- 退出编辑：移除工具栏子视图 + 窗口 `setFrame(preEditFrame)` 恢复原尺寸
- **全程无跨窗口创建/销毁/焦点切换** → 崩溃向量消除

### 2) 图形必须先 append 进历史，再 replace 更新

```swift
// 开始拖拽：append（否则工具栏工具「画了不显示」）
pin.addEditAnnotation(annotation)     // snapshot + append
// 拖拽中：replace（不产生新 undo 栈项）
pin.replaceEditAnnotation(annotation) // 按 id 替换
```

### 3) 完成/取消语义

- `finishEdit()`：`renderComposite()` 把 `editHistory.current` 烘焙进 `image` → 更新视图 → 恢复窗口尺寸 → `editHistory.reset()`
- `cancelEdit()`：丢弃 `editHistory`，图像回到进入编辑前的 `image` → 恢复窗口尺寸

### 4) 键盘/鼠标在编辑态的分流

- 空格 `keyCode==49`：进入/完成编辑切换
- Esc `keyCode==53`：编辑态 = 取消；非编辑态 = 关闭贴图
- ⌘Z / ⇧⌘Z：undo/redo（会先 `cancelDrawing()` 清掉拖拽中的半成品）
- 鼠标 `mouseDown`：编辑态且点在 `imageRect` 内 + 有选中工具 → 绘制；点工具栏区 → 交还按钮
- 拖拽移动/边缘缩放/滚轮缩放/双击关闭**只在非编辑态**生效
- 拖拽用 **`NSEvent.mouseLocation`** 全局坐标（窗口坐标会随窗口移动而漂移，之前导致缩放抖动）

## 已知坑（复测用）

1. **贴图必须成为 first responder**：`PinContentView.acceptsFirstResponder = true`，且 `mouseDown` 里 `makeFirstResponder(self)`，否则空格键不到。
2. **isFlipped**：`PinContentView.isFlipped = true`，图像用 `respectFlipped: true` 绘制；标注坐标用 top-left 归一化。
3. **不要给工具栏用 NotificationCenter 监听文字结束**：文字编辑用 `NSTextViewDelegate` + `objc_setAssociatedObject` 持有协调器，避免观察者在销毁时悬空。
4. **窗口坐标不要用于拖拽增量**：统一 `NSEvent.mouseLocation`。
5. **不要回退成子窗口方案**：一旦回到独立子窗口工具栏，「完成/取消」崩溃会复现。

## 构建 / 安装 / 回归

```bash
cd /Users/shanyuefengcheng/Desktop/A_Work/GGCopy

# 单元测试
swift test --package-path .

# 构建 + 安装（先移走旧包再复制，避免运行中 app 二进制不更新）
bash scripts/install.sh

# 贴图编辑器回归（不需要屏幕录制权限；创建测试贴图并走完 绘制→撤销→重做→完成→再进→取消→关闭）
open -a /Applications/GGCopy.app --args --self-test-pin
sleep 4
cat /tmp/ggcopy.log | tail -15
# 期望最后一行: SELF-TEST PASS: pin edit/draw/undo/redo/finish/cancel/close
```

## 手动验收清单

1. ⇧⌘A 截图 → 选区 → 「贴图」
2. 点贴图 → 空格 → 工具栏**紧贴贴图下方**，贴图不消失
3. 选图形（如矩形）→ 选颜色/粗细 → 在贴图上拖拽 → 图形可见
4. ⌘Z 撤销 → 图形消失；⇧⌘Z 重做 → 回来
5. 「完成」→ 工具栏消失、标注保留、**不崩溃**
6. 再空格 → 画 → 「取消」→ 回到上次完成的样子
7. 非编辑态：拖边缘缩放、双击关闭、滚轮缩放、多贴图层叠

import AppKit
import GGCopyCore

/// Draws annotations in a given rect. Annotations are normalized (0...1) so the same
/// drawing works for both the on-screen overlay preview and the final export.
enum AnnotationRenderer {
    static func nsColor(_ c: AnnotationColor, alpha: Double = 1) -> NSColor {
        NSColor(calibratedRed: c.r, green: c.g, blue: c.b, alpha: min(1, c.a * alpha))
    }

    /// Draw all annotations into `rect` (points). `mosaicSource` provides the underlying image for mosaic tiles.
    static func draw(_ annotations: [Annotation], in rect: CGRect, ctx: CGContext, mosaicSource: CGImage?, imageScale: CGFloat, isPreview: Bool) {
        for a in annotations {
            let p1 = point(a.x1, a.y1, rect), p2 = point(a.x2, a.y2, rect)
            let color = nsColor(a.color)
            switch a.kind {
            case .rect, .highlight:
                let r = CGRect(x: min(p1.x, p2.x), y: min(p1.y, p2.y), width: abs(p2.x - p1.x), height: abs(p2.y - p1.y))
                if a.kind == .highlight {
                    color.withAlphaComponent(0.35).setFill(); ctx.fill(r)
                } else if a.filled {
                    color.withAlphaComponent(0.35).setFill(); ctx.fill(r)
                    color.setStroke(); ctx.setLineWidth(a.strokeWidth); ctx.stroke(r)
                } else {
                    color.setStroke(); ctx.setLineWidth(a.strokeWidth); ctx.stroke(r)
                }
            case .ellipse:
                let r = CGRect(x: min(p1.x, p2.x), y: min(p1.y, p2.y), width: abs(p2.x - p1.x), height: abs(p2.y - p1.y))
                if a.filled { color.withAlphaComponent(0.35).setFill(); ctx.fillEllipse(in: r) }
                color.setStroke(); ctx.setLineWidth(a.strokeWidth); ctx.strokeEllipse(in: r)
            case .line:
                color.setStroke(); ctx.setLineWidth(a.strokeWidth)
                ctx.move(to: p1); ctx.addLine(to: p2); ctx.strokePath()
            case .arrow:
                drawArrow(from: p1, to: p2, color: color, width: a.strokeWidth, ctx: ctx)
            case .pen:
                guard a.points.count > 1 else { break }
                color.setStroke(); ctx.setLineWidth(a.strokeWidth); ctx.setLineCap(.round); ctx.setLineJoin(.round)
                let pts = a.points.map { point($0.x, $0.y, rect) }
                ctx.move(to: pts[0]); pts.dropFirst().forEach { ctx.addLine(to: $0) }
                ctx.strokePath()
            case .mosaic:
                let r = CGRect(x: min(p1.x, p2.x), y: min(p1.y, p2.y), width: abs(p2.x - p1.x), height: abs(p2.y - p1.y))
                let local = CGRect(x: r.minX - rect.minX, y: r.minY - rect.minY, width: r.width, height: r.height)
                drawMosaic(in: r, localRect: local, ctx: ctx, source: mosaicSource, imageScale: imageScale)
            case .text:
                drawText(a.text, at: p1, fontSize: a.fontSize, color: color, ctx: ctx)
            case .number:
                drawNumber(a.text, at: p1, diameter: max(22, a.fontSize + 6), color: color, ctx: ctx)
            }
        }
    }

    private static func point(_ nx: Double, _ ny: Double, _ rect: CGRect) -> CGPoint {
        CGPoint(x: rect.minX + CGFloat(nx) * rect.width, y: rect.minY + CGFloat(ny) * rect.height)
    }

    static func drawArrow(from: CGPoint, to: CGPoint, color: NSColor, width: Double, ctx: CGContext) {
        let w = CGFloat(width)
        color.setStroke(); color.setFill(); ctx.setLineWidth(w); ctx.setLineCap(.round)
        ctx.move(to: from); ctx.addLine(to: to); ctx.strokePath()
        let angle = atan2(to.y - from.y, to.x - from.x)
        let head = max(10, w * 4)
        let a1 = angle + .pi * 0.82, a2 = angle - .pi * 0.82
        ctx.move(to: to)
        ctx.addLine(to: CGPoint(x: to.x + head * cos(a1), y: to.y + head * sin(a1)))
        ctx.addLine(to: CGPoint(x: to.x + head * cos(a2), y: to.y + head * sin(a2)))
        ctx.closePath(); ctx.fillPath()
    }

    static func drawMosaic(in r: CGRect, localRect: CGRect, ctx: CGContext, source: CGImage?, imageScale: CGFloat) {
        guard let source, r.width > 1, r.height > 1 else {
            NSColor(white: 0.85, alpha: 0.6).setFill(); ctx.fill(r); return
        }
        let blockSize: CGFloat = 12
        let cols = max(1, Int(r.width / blockSize)), rows = max(1, Int(r.height / blockSize))
        let small = CGSize(width: cols, height: rows)
        guard let smallCtx = CGContext(data: nil, width: cols, height: rows, bitsPerComponent: 8, bytesPerRow: 0,
                                       space: CGColorSpaceCreateDeviceRGB(), bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue) else { return }
        smallCtx.interpolationQuality = .medium
        let cropRect = CGRect(x: max(0, localRect.minX * imageScale), y: max(0, localRect.minY * imageScale),
                              width: max(1, localRect.width * imageScale), height: max(1, localRect.height * imageScale))
        guard let region = source.cropping(to: cropRect) else { return }
        smallCtx.draw(region, in: CGRect(origin: .zero, size: small))
        guard let smallImg = smallCtx.makeImage() else { return }
        ctx.saveGState()
        ctx.interpolationQuality = .none
        ctx.translateBy(x: 0, y: r.maxY + r.minY)
        ctx.scaleBy(x: 1, y: -1)
        ctx.draw(smallImg, in: r)
        ctx.restoreGState()
    }

    static func drawText(_ text: String, at p: CGPoint, fontSize: Double, color: NSColor, ctx: CGContext) {
        let attrs: [NSAttributedString.Key: Any] = [.font: NSFont.systemFont(ofSize: fontSize, weight: .semibold), .foregroundColor: color]
        let str = NSAttributedString(string: text, attributes: attrs)
        let line = CTLineCreateWithAttributedString(str)
        ctx.saveGState()
        ctx.textMatrix = .identity
        // CGContext is bottom-left; AppKit text drawing flips via NSGraphicsContext.
        NSGraphicsContext.saveGraphicsState()
        let g = NSGraphicsContext(cgContext: ctx, flipped: true)
        NSGraphicsContext.current = g
        str.draw(at: p)
        NSGraphicsContext.restoreGraphicsState()
        ctx.restoreGState()
        _ = line
    }

    static func drawNumber(_ text: String, at p: CGPoint, diameter: CGFloat, color: NSColor, ctx: CGContext) {
        let r = CGRect(x: p.x - diameter / 2, y: p.y - diameter / 2, width: diameter, height: diameter)
        color.setFill(); ctx.fillEllipse(in: r)
        let attrs: [NSAttributedString.Key: Any] = [.font: NSFont.boldSystemFont(ofSize: diameter * 0.55), .foregroundColor: NSColor.white]
        let str = NSAttributedString(string: text, attributes: attrs)
        let size = str.size()
        NSGraphicsContext.saveGraphicsState()
        NSGraphicsContext.current = NSGraphicsContext(cgContext: ctx, flipped: true)
        str.draw(at: CGPoint(x: p.x - size.width / 2, y: p.y - size.height / 2))
        NSGraphicsContext.restoreGraphicsState()
    }

    /// Bounding box of an annotation in points (for hit testing / eraser).
    static func bounds(of a: Annotation, in rect: CGRect) -> CGRect {
        let b = a.bounds
        return CGRect(x: rect.minX + CGFloat(b.minX) * rect.width, y: rect.minY + CGFloat(b.minY) * rect.height,
                      width: CGFloat(b.maxX - b.minX) * rect.width, height: CGFloat(b.maxY - b.minY) * rect.height)
    }
}

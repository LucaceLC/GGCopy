import AppKit
import GGCopyCore

/// Grid of recent screenshots. Double-click to pin, ⌘C to copy, Delete to remove.
final class HistoryViewController: NSViewController, NSCollectionViewDataSource, NSCollectionViewDelegate {
    private let history: HistoryStore
    private let settings: AppSettings
    private let onPin: (NSImage) -> Void
    private let onCopy: (NSImage) -> Void
    private var collectionView: NSCollectionView!
    private var images: [(HistoryEntry, NSImage)] = []

    init(history: HistoryStore, settings: AppSettings, onPin: @escaping (NSImage) -> Void, onCopy: @escaping (NSImage) -> Void) {
        self.history = history; self.settings = settings; self.onPin = onPin; self.onCopy = onCopy
        super.init(nibName: nil, bundle: nil)
    }
    required init?(coder: NSCoder) { fatalError() }

    override func loadView() {
        let v = NSView(frame: NSRect(x: 0, y: 0, width: 640, height: 420))
        let layout = NSCollectionViewFlowLayout()
        layout.itemSize = NSSize(width: 140, height: 120)
        layout.minimumInteritemSpacing = 8
        layout.minimumLineSpacing = 8
        layout.sectionInset = NSEdgeInsets(top: 12, left: 12, bottom: 12, right: 12)
        collectionView = NSCollectionView(frame: v.bounds)
        collectionView.collectionViewLayout = layout
        collectionView.dataSource = self
        collectionView.delegate = self
        collectionView.isSelectable = true
        collectionView.backgroundColors = [.clear]
        collectionView.autoresizingMask = [.width, .height]
        v.addSubview(collectionView)
        view = v
        reload()
    }

    override func viewDidAppear() {
        super.viewDidAppear()
        view.window?.title = "GGCopy 历史记录（双击贴图 · 回车复制）"
    }

    func reload() {
        images = history.entries.compactMap { e -> (HistoryEntry, NSImage)? in
            guard let img = NSImage(contentsOf: e.fileURL) else { return nil }
            return (e, img)
        }
        collectionView.reloadData()
    }

    func collectionView(_ collectionView: NSCollectionView, numberOfItemsInSection section: Int) -> Int { images.count }

    func collectionView(_ collectionView: NSCollectionView, itemForRepresentedObjectAt indexPath: IndexPath) -> NSCollectionViewItem {
        let item = collectionView.makeItem(withIdentifier: .init("Thumb"), for: indexPath) as? HistoryItem ?? HistoryItem()
        item.identifier = .init("Thumb")
        item.setImage(images[indexPath.item].1)
        item.onPin = { [weak self] img in self?.onPin(img) }
        return item
    }

    func collectionView(_ collectionView: NSCollectionView, didSelectItemsAt indexPaths: Set<IndexPath>) {
        // single-select: copy on Enter via keyDown in HistoryItem
    }

    override func keyDown(with event: NSEvent) {
        guard let idx = collectionView.selectionIndexPaths.first?.item, images.indices.contains(idx) else { return }
        let img = images[idx].1
        if event.keyCode == 36 || event.keyCode == 76 { onCopy(img) }                 // Enter
        if event.keyCode == 51 { history.remove(images[idx].0); reload() }             // Delete
    }
}

final class HistoryItem: NSCollectionViewItem {
    var onPin: ((NSImage) -> Void)?
    private let iv = NSImageView()
    private let label = NSTextField(labelWithString: "")
    override func loadView() {
        let v = NSView(frame: NSRect(x: 0, y: 0, width: 140, height: 120))
        iv.frame = NSRect(x: 0, y: 18, width: 140, height: 100)
        iv.imageScaling = .scaleProportionallyUpOrDown
        iv.wantsLayer = true
        iv.layer?.borderWidth = 1
        iv.layer?.borderColor = NSColor.separatorColor.cgColor
        iv.layer?.cornerRadius = 6
        iv.layer?.masksToBounds = true
        label.frame = NSRect(x: 0, y: 0, width: 140, height: 16)
        label.font = .systemFont(ofSize: 10)
        label.textColor = .secondaryLabelColor
        label.alignment = .center
        v.addSubview(iv); v.addSubview(label)
        view = v
        let tap = NSClickGestureRecognizer(target: self, action: #selector(doubleTap(_:)))
        tap.numberOfClicksRequired = 2
        v.addGestureRecognizer(tap)
    }
    func setImage(_ img: NSImage) {
        iv.image = img
        let scale = img.size.width > 0 ? img.recommendedLayerContentsScale(1) : 1
        label.stringValue = "\(Int(img.size.width * scale))×\(Int(img.size.height * scale))"
    }
    @objc private func doubleTap(_ g: NSClickGestureRecognizer) {
        guard let img = iv.image else { return }
        onPin?(img)
    }
}

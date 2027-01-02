# Architecture

Dameview is a Windows image viewer distributed as a single Native AOT executable. It uses Win32 for the window and message loop, WIC for raster decoding, and Direct2D for rendering its custom UI.

## Project boundaries

Production code is split into four projects:

- `Dameview.Model` is the model of what is being viewed: the workspace, panes and tabs, folder navigation, viewports, and image representations. It does not depend on Windows, rendering, or UI code. App services without platform dependencies, such as settings, commands, and notifications, still belong in the executable. Unlike the other libraries, it hides its internals from the executable: what is public is safe to call from the app, and anything that could leave the model inconsistent, such as changing a pane's tabs without the workspace knowing, stays internal.
- `Dameview.Win32` contains low-level Windows mechanisms such as windowing, input translation, COM-initialized worker queues, the WinHTTP transport, and shell integration. These mechanisms do not depend on Model or the executable's application model.
- `Dameview.UI` is the app-independent UI framework: the element tree, layout, animation, and generic controls. It draws with Direct2D and takes input from Win32, but knows nothing of the app's panels, settings, or themes.
- `Dameview` is the executable. It contains the frontend and application-specific workflows, and references all three libraries.

The project graph is deliberately one-way. Each arrow points from a project to a project it references.

```mermaid
flowchart LR
    App[Dameview] --> Model[Dameview.Model]
    App --> UI[Dameview.UI]
    App --> Win32[Dameview.Win32]
    UI --> Win32
```

`Dameview.Win32` is not intended to contain every Windows-specific implementation. WIC decoding and Direct2D rendering remain in the executable because they implement Dameview's imaging and presentation workflows.

Within a project, folders and namespaces group related responsibilities; they are not independent layers and do not have a separately enforced dependency graph. Some responsibilities span projects, with the viewing model in Model and its Windows and GPU implementations in the executable.

## Runtime flow

`Dameview` is a multi-mode executable. `Program` selects viewer or installer/uninstaller mode. In viewer mode, `DameviewApp` is the composition root: it creates the window, renderer, workspace, services, and UI, then connects them.

The main interaction flow is:

1. `AppWindow` translates native window messages into window and input events.
2. `DameviewApp` routes those events to the UI or application commands.
3. Commands and UI actions update the workspace or an active viewing session.
4. State changes update the presentation and request a frame.
5. `D2DRenderer` draws the frame supplied by the UI.

Rendering is demand-driven. Input, state changes, and completed background work request frames. Active animations request subsequent or delayed frames; while nothing changes, the application does not continuously render.

## Ownership

The names below are responsibility areas, generally reflected by folders and namespaces.

`Viewing` owns the workspace, panes, tabs, viewing sessions, and viewport state. The workspace is the source of truth for its layout and active content; the UI presents that state rather than duplicating it.

`Imaging` turns files into image representations suitable for presentation. Model contains the representations and policies used by viewing. The executable contains loading coordination, WIC decoding, animated-image handling, thumbnails, caching, and tiled-image support.

An `IImageFormat` lists the extensions it handles and creates a decoder per worker. `ImageFormats` routes full images, thumbnails and export to the first matching format. `RasterImageFormat` reads the header to choose between a still bitmap, an animation, and tiles, and leaves decoding to an `IRasterCodec`. `IcoImageFormat` shows only the best of the images an icon holds. The WIC raster format comes last because WIC tries to recognize files by content regardless of extension.

For export, the decoder opens an `IImageExport` that supplies straight-alpha pixels with orientation applied. The clipboard command packs those rows into clipboard memory, so formats know nothing about the clipboard.

`UI` owns layout, interaction, animation, and drawing. `Rendering` owns the Direct2D and Direct3D infrastructure and frame lifecycle. Logical viewing state and decodable image data live outside both so they survive graphics-resource recreation.

`Commands` defines the application actions exposed by the viewer and maps keyboard shortcuts to those actions. Each command is defined whole in `AppCommands`: its settings id, label, shortcut scope, default shortcuts, when it can run, and what it does. A command is invoked with a `CommandContext` naming its target, such as a tab or an image file: shortcuts and the command palette aim at the active tab, while a button aims at its own pane's tab and a context menu at whatever was right-clicked, such as a background tab or a gallery item. Commands work through `ICommandHost`, which `DameviewApp` implements; the UI runs them through `ICommandRunner`. Direct manipulation such as selecting or dragging tabs is not a command: the UI calls `ViewerWorkspace` for it.

`Settings` owns persisted application preferences and delivers changes to the running application. The executable applies those preferences to the viewing model, UI presentation, and native window behavior.

`Updates` owns release discovery, download state, and update handoff. `Installation` owns Dameview's install, uninstall, registration, and relaunch workflows. Both use native mechanisms from `Dameview.Win32` while keeping application policy in the executable.

## Threading

The window thread owns most mutable application state and the Direct2D resources used for display. Background workers own any Direct2D resources they use. File scanning, image decoding, thumbnail loading, tile production, and update work run in the background. Results return to the window thread before changing application or presentation state. Work that uses COM runs on COM-initialized workers.

## Workspace model

`ViewerWorkspace` represents the pane layout as a binary tree. `ViewerPane` objects are its leaves, and `WorkspaceSplit` objects divide the available area between two child nodes. Each pane owns a non-empty group of tabs and its active-tab selection; each tab is a `ViewerSession`.

For example, a workspace with three panes may appear as follows. Square brackets mark the active tab in each pane.

```text
+---------------------------+---------------------------+
| Pane A                    | Pane B                    |
| Tabs: cat.jpg | [dog.jpg] | Tabs: [map.png]           |
| Session: dog.jpg          | Session: map.png          |
+---------------------------+---------------------------+
| Pane C                                                |
| Tabs: [diagram.png]                                   |
| Session: diagram.png                                  |
+-------------------------------------------------------+
```

The same layout forms the tree below. Pane A has two sessions but only one image panel. Switching tabs rebinds that panel to the selected session. The inactive tab keeps its image and viewport.

```mermaid
flowchart TD
    Workspace[ViewerWorkspace] --> Root[WorkspaceSplit · stacked]
    Root --> Top[WorkspaceSplit · side by side]
    Root --> C[Pane C]
    Top --> A[Pane A]
    Top --> B[Pane B]
    A --> Cat[ViewerSession · cat.jpg]
    A -->|active| Dog[ViewerSession · dog.jpg]
    A -.->|shown by| View[ViewerPaneView]
    View --> Panel[ImagePanel]
    Panel -.->|borrows image and viewport| Dog
```

Workspace operations mutate this model directly. `WorkspaceView` mirrors the tree for presentation, retaining views for panes that survive a layout change, but it is not a second source of workspace state.

## Custom UI

The UI is a retained tree rooted at `ViewerUi` and managed by `UiRoot`. `UiHost` connects the tree to the Direct2D device it draws on and the clock that animates it. Each `UiElement` owns its children, desired size, arranged bounds, visual state, and element-specific interaction and drawing behavior.

Layout uses a measure-and-arrange pass in device-independent pixels. `UiRoot` reruns layout when the surface size or DPI changes, or when an element invalidates layout. An element keeps its measured size until it is offered another one, or it or something inside it invalidates layout, so an element must invalidate itself when anything `MeasureCore` reads changes.

`UiElement.Measure` and `Arrange` apply the element's margin, alignment and max size around `MeasureCore`/`ArrangeCore`, so containers only hand children slots. By default an element overlays its children across its whole area. Panels compose `StackPanel`, `Overlay` and `Surface`, and override the core methods only for real layout logic such as virtualization or anchored popups. Hidden children aren't laid out, so their bounds go stale.

`AppWindow` reports pointer positions in physical pixels. `UiRoot` converts them to device-independent pixels, hit-tests the tree from front to back, and bubbles pointer events from the target through its ancestors. The root also owns hover, keyboard focus, pointer capture, cursor selection, focus navigation, and routing of key and text input.

### One viewer frame

The order matters for split panes. Animations advance first, then layout settles the pane sizes, which can refit viewports. Only then does the workspace sync the viewports, so followers take the leader's final view, and image panels position images and mark changed pixels before the renderer draws. The leader is the viewport the user last zoomed, panned or turned, never one that merely changed because its pane was resized or showed another image.

```mermaid
sequenceDiagram
    participant Window as AppWindow
    participant App as DameviewApp
    participant UI as ViewerUi
    participant GPU as D2DRenderer
    Window->>App: RenderFrame
    App->>UI: BeginFrame
    UI->>UI: Advance animations
    App->>GPU: Render
    GPU->>UI: PrepareFrame
    UI->>UI: Refresh panes, arrange, sync viewports, prepare images
    UI-->>GPU: Dirty region
    GPU->>UI: DrawFrame with region to redraw
    GPU->>GPU: Present
    GPU-->>App: Return from Render
    App->>UI: EndFrame
    opt More updates due
        UI->>Window: Request an immediate or delayed frame
    end
```

`D2DRenderer` accounts for the previous frame's changes when reusing a swap chain buffer. A stale buffer needs a full redraw. During drawing, `UiDrawContext` walks the tree recursively and applies each element's position, clip, and inherited opacity before drawing it with Direct2D.

UI objects may retain element-specific Direct2D resources that are expensive to recreate. Text is described by `UiFont` values, and the host's `UiTextLayoutCache` owns the DirectWrite formats and layouts behind them. `UiDrawContext` is frame-local and carries borrowed drawing state through the tree.

## Image representations and caching

### From a file to a presenter

`ImagePipeline` looks up each request by path and variant. On a miss, the variant chooses the source and its worker queue. The source returns a `LoadedImage`, either temporary pixels for upload or a representation ready to display. The dashed arrows show which presenter `ImagePanel` creates when a tab displays that representation.

```mermaid
flowchart TD
    Request[ImagePipeline.Request] --> Cache{Cached bitmap?}
    Cache -->|hit| Lease[CachedBitmapLease]
    Cache -->|full image miss| File[FileImageSource]
    Cache -->|thumbnail miss| Thumb[ThumbnailSource]
    File --> Formats[ImageFormats]
    Thumb --> Formats
    Formats -->|full| Raster[RasterImageFormat]
    Formats -->|full| Svg[SvgImageFormat]
    Formats -->|full| Ico[IcoImageFormat]
    Ico --> Pixels
    Raster -->|still| Pixels[DecodedImageUpload]
    Formats -->|thumbnail| Pixels
    Pixels --> Upload[BitmapUploader]
    Upload --> Store[RenderBitmapCache]
    Store --> Lease
    Raster -->|animated| Animation[AnimatedImageRepresentation]
    Raster -->|tiled| Tiles[TiledImageRepresentation]
    Lease -.-> BitmapPresenter
    Animation -.-> AnimatedImagePresenter
    Svg --> Tiles
    Tiles -.-> TiledImagePresenter
```

The worker uploads pixels to Direct3D textures. The window thread wraps them in a `GpuImage` and puts it in the cache for that variant. Each requester gets its own lease on the same image.

Most images are one BGRA texture. A JPEG usually keeps its brightness and colour in separate textures, as the file stores them, which takes less memory; Direct2D combines them while drawing. Code that draws a `GpuImage` doesn't need to know which kind it is.

Representations returned directly by a decoder have a single owner. If two tabs request the same animation, the highest-priority requester gets the first result. The pipeline starts a separate load for the other tab.

Consumers keep a request alive while they want the result. The pipeline prioritizes shared work by the most urgent request and cancels work when the last requester leaves. A preload never evicts anything. When a full image's header shows it would not be cached, the worker skips the preload before decoding pixels. Thumbnails can't tell their size up front, so a thumbnail preload is only checked once decoded.

### Opening an image in a tab

When launched with an image, Dameview starts its thumbnail request before creating the window. Workers can decode immediately and wait for the renderer and window context to upload and deliver results. The opening tab joins that request before the app releases its own subscription.

The tab asks for the full image first. A cache hit calls back before `Request` returns, so the tab can skip the thumbnail entirely. On a miss, a thumbnail can arrive while the full image is still loading.

```mermaid
sequenceDiagram
    participant Session as ViewerSession
    participant Loader as ViewerImageLoader
    participant Pipeline as ImagePipeline
    Session->>Loader: Load path
    Loader->>Pipeline: Request full image
    alt Full image cached
        Pipeline-->>Loader: Complete immediately with a lease
        Loader-->>Session: Show full image
    else Full image pending
        Loader->>Pipeline: Request thumbnail
        opt Thumbnail succeeds first
            Pipeline-->>Loader: Thumbnail lease
            Loader-->>Session: Show preview
        end
        Pipeline-->>Loader: Full image result
        Loader->>Loader: Release thumbnail request
        Loader-->>Session: Show full image or report failure
    end
```

The session owns the image it accepts. When it replaces an image, it notifies the UI before disposing the previous one, so the panel can release its presenter while the borrowed representation is still valid. The panel keeps a blurred copy of the preview for the fade into the full image.

`ImagePanel` handles input, the viewport and the preview fade, and draws its image through an `IImagePresenter` made for the kind of representation it shows. The presenter owns the GPU resources drawn from the representation. `BitmapPresenter` keeps a pre-scaled copy of a cached bitmap for the current still viewport, avoiding repeated high-quality scaling while the viewport stays unchanged. `AnimatedImagePresenter` copies each frame into a bitmap of its own. `TiledImagePresenter` owns a bounded set of GPU tiles rather than constructing one full-size bitmap.

## Graphics devices

The window first renders on WARP, Direct3D's software rasterizer. Unless the user chose software rendering, it then moves to the graphics card. To avoid competing with the initial image load, hardware device creation starts in the background once the window shows its first preview or full image. An empty window starts it immediately, and a slow load can delay it only briefly. `RenderDeviceSwitch` decides when to start, then moves `D2DRenderer` to the new device and has device-bound resources recreated on it. Logical state lives outside `Rendering` and `UI`, so only GPU resources are affected, but anything holding a device-bound value, such as the device context, must pick up the new one. Cached bitmaps are copied across on the window thread during the switch, so preloads wait until it is done. Changing the setting while running switches the same way, in either direction. High-quality rescales and preview blurs are slow on WARP, so they wait until the app is on the device it stays on.

## Installation and updates

`InstallerApp` uses the same window, renderer, and custom UI infrastructure as the viewer, while `AppInstallation` owns the install and uninstall workflow.

Installation is per-user. It copies the executable to its installed location and creates the shortcut, installed-program entry, and image-viewer registration through mechanisms provided by `Dameview.Win32`. Running a portable copy does not create or modify that installed state unless installation is requested.

`UpdateService` checks releases and downloads an update while the viewer is running. The downloaded executable then installs itself silently, the same way winget runs it, while the viewer stays open on its renamed file. If that succeeds, the viewer closes and starts the new version; if it fails or takes too long, the viewer reports it and keeps running, and the log has the reason. The replaced executable is deleted later by the installed viewer, once nothing runs it. Older versions run newer ones this way, so the silent install arguments and their exit code must stay compatible.

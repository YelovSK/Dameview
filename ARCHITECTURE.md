# Architecture

Dameview is a Windows image viewer distributed as a single Native AOT executable. It uses Win32 for the window and message loop, WIC for image decoding, and Direct2D for rendering its custom UI.

## Project boundaries

Production code is split into four projects:

- `Dameview.Model` is the model of what is being viewed: the workspace, panes and tabs, folder navigation, viewports, and image representations. It does not depend on Windows, rendering, or UI code. App services without platform dependencies, such as settings, commands, and notifications, still belong in the executable.
- `Dameview.Win32` contains low-level Windows mechanisms such as windowing, input translation, COM-initialized worker queues, the WinHTTP transport, and shell integration. These mechanisms do not depend on Model or the executable's application model.
- `Dameview.UI` is the app-independent UI framework: the element tree, layout, animation, and generic controls. It draws with Direct2D and takes input from Win32, but knows nothing of the app's panels, settings, or themes.
- `Dameview` is the executable. It contains the frontend and application-specific workflows, and references all three libraries.

The project graph is deliberately one-way:

```text
Dameview -> Dameview.Model
Dameview -> Dameview.UI -> Dameview.Win32
Dameview -> Dameview.Win32
```

`Dameview.Win32` is not intended to contain every Windows-specific implementation. WIC decoding and Direct2D rendering remain in the executable because they implement Dameview's imaging and presentation workflows.

Within a project, folders and namespaces group related responsibilities; they are not independent layers and do not have a separately enforced dependency graph. Some responsibilities span projects, with the viewing model in Model and its Windows and GPU implementations in the executable.

## Runtime flow

`Dameview` is a multi-mode executable. `Program` selects viewer, installer/uninstaller, or update-helper mode. In viewer mode, `DameviewApp` is the composition root: it creates the window, renderer, workspace, services, and UI, then connects them.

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

Each kind of file is an `IImageFormat`, which lists its extensions and loads its files into representations. `ImageFormats` sends each file to the first format that can open it. `RasterImageFormat` covers pixel-based formats: it reads the header to choose between a static image, an animation, and tiles, and leaves the decoding to an `IRasterCodec`. WIC is the only codec, and it comes last because it accepts any file. To hand an image to another app, such as through the clipboard, a format opens an `IImageExport`: the image as it is shown, in straight-alpha pixels. The clipboard command packs that into clipboard memory, so formats know nothing about the clipboard.

`UI` owns layout, interaction, animation, and drawing. `Rendering` owns the Direct2D and Direct3D infrastructure and frame lifecycle. Logical viewing state and decodable image data live outside both so they survive graphics-resource recreation.

`Commands` defines the application actions exposed by the viewer and maps keyboard shortcuts to those actions. Each command is defined whole in `AppCommands`: its settings id, label, shortcut scope, default shortcuts, when it can run, and what it does. A command is invoked with a `CommandContext` naming its target, such as a tab or an image file: shortcuts and the command palette aim at the active tab, while a button aims at its own pane's tab and a context menu at whatever was right-clicked, such as a background tab or a gallery item. Commands work through `ICommandHost`, which `DameviewApp` implements; the UI runs them through `ICommandRunner`. Direct manipulation such as selecting or dragging tabs is not a command and goes through `IViewerActions`.

`Settings` owns persisted application preferences and delivers changes to the running application. The executable applies those preferences to the viewing model, UI presentation, and native window behavior.

`Updates` owns release discovery, download state, and update handoff. `Installation` owns Dameview's install, uninstall, registration, and relaunch workflows. Both use native mechanisms from `Dameview.Win32` while keeping application policy in the executable.

## Threading

Most mutable application state and all Direct2D resources belong to the window thread. File scanning, image decoding, thumbnail loading, tile production, and update work run in the background. Results return to the window thread before changing application or presentation state. Work that uses COM runs on COM-initialized workers.

## Workspace model

`ViewerWorkspace` represents the pane layout as a binary tree. `ViewerPane` objects are its leaves, and `WorkspaceSplit` objects divide the available area between two child nodes. Each pane owns a non-empty group of tabs and its active-tab selection; each `ViewerTab` owns one `ViewerSession`.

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

The upper area is split into panes A and B, and that combined area is split from pane C. More complex layouts are formed by nesting the same two-way split.

Workspace operations mutate this model directly. `WorkspaceView` mirrors the tree for presentation, retaining views for panes that survive a layout change, but it is not a second source of workspace state.

## Custom UI

The UI is a retained tree rooted at `ViewerUi` and managed by `UiRoot`. Each `UiElement` owns its children, desired size, arranged bounds, visual state, and element-specific interaction and drawing behavior.

Layout uses a measure-and-arrange pass in device-independent pixels. `UiRoot` reruns layout when the surface size or DPI changes, or when an element invalidates layout.

`UiElement.Measure` and `Arrange` apply the element's margin, alignment and max size around `MeasureCore`/`ArrangeCore`, so containers only hand children slots. By default an element overlays its children across its whole area. Panels compose `StackPanel`, `Overlay` and `Surface`, and override the core methods only for real layout logic such as virtualization or anchored popups. Hidden children aren't laid out, so their bounds go stale.

`AppWindow` reports pointer positions in physical pixels. `UiRoot` converts them to device-independent pixels, hit-tests the tree from front to back, and bubbles pointer events from the target through its ancestors. The root also owns hover, keyboard focus, pointer capture, cursor selection, focus navigation, and routing of key and text input.

`ViewerUi.Update` advances animations and reports whether another frame is needed. During rendering, `UiDrawContext` walks the tree recursively and applies each element's position, clip, and inherited opacity before drawing it with Direct2D. `D2DRenderer` owns the graphics device, swap chain, and frame lifecycle. UI objects may retain element-specific Direct2D resources that are expensive to recreate. Text is described by `UiFont` values, and the root's `UiTextLayoutCache` owns the DirectWrite formats and layouts behind them. `UiDrawContext` is frame-local and carries borrowed drawing state through the tree.

## Image representations and caching

A source loads either the pixels of a still image or a representation. The pipeline uploads the pixels and caches the bitmap, whose lease is the representation consumers get. Animated images use an animation session, and images that exceed normal bitmap limits use a tiled source. Every representation can be shown as it is. A viewing session owns its accepted representation and disposes it when it is replaced or the session closes; presentation code borrows it.

All images, full or thumbnail, come from `ImagePipeline`. A consumer requests an image by path and variant at a priority, such as a preload, a gallery thumbnail, or the image on display, and holds the returned handle while it wants the image. The pipeline loads each image once however many requests share it, in the order of the most urgent request, and stops loading what nobody wants anymore. A source per variant does the loading on its own workers: `FileImageSource` decodes full images and `ShellThumbnailSource` asks the Windows shell for thumbnails. Static images are uploaded to the GPU on the same worker and kept in a `RenderBitmapCache` per variant; requesters receive leases that keep their entries from being evicted. A preload never evicts anything, and is dropped after its header is read if it would not fit. Tiled and animated images are not cached and go to a single requester. `ViewerImageLoader` is how a tab uses the pipeline: it shows the thumbnail until the full image arrives, and the image panel blurs it and fades it out once it does.

`ImagePanel` handles input, the viewport and the preview fade, and draws its image through an `IImagePresenter` made for the kind of representation it shows. The presenter owns the GPU resources drawn from the representation. `BitmapPresenter` keeps a pre-scaled copy of a cached bitmap for the current still viewport, avoiding repeated high-quality scaling while the viewport stays unchanged. `AnimatedImagePresenter` copies each frame into a bitmap of its own. `TiledImagePresenter` owns a bounded set of GPU tiles rather than constructing one full-size bitmap.

## Graphics devices

Loading the display driver dominates startup, so the window first renders on WARP, Direct3D's software rasterizer, while the hardware device is created in the background. Once it is ready, `D2DRenderer` switches to it and device-bound resources are recreated on the new device. Logical state lives outside `Rendering` and `UI`, so only GPU resources are affected, but anything holding a device-bound value, such as the device context, must pick up the new one. Cached bitmaps are copied across on the window thread during the switch, so preloads wait until it is done.

## Installation and updates

`InstallerApp` uses the same window, renderer, and custom UI infrastructure as the viewer, while `AppInstallation` owns the install and uninstall workflow.

Installation is per-user. It copies the executable to its installed location and creates the shortcut, installed-program entry, and image-viewer registration through mechanisms provided by `Dameview.Win32`. Running a portable copy does not create or modify that installed state unless installation is requested.

`UpdateService` checks releases and downloads an update while the viewer is running. Applying it launches a temporary copy of the current executable and closes the viewer. The helper waits for the old process, delegates replacement and registration to `AppInstallation`, relaunches the installed copy, and schedules its temporary files for deletion.

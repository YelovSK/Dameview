# Changelog

## 1.22.0 - 2026-12-29

### New

- Optional setting for preloading online-only files, such as those in OneDrive. It's off by default.
- Preloading can be turned off by setting "Preload ahead" to 0.

### Improvements

- Images and files dragged over a tab strip turn into a tab, showing where they will land.
- Updates are installed before Dameview closes, so if one fails, it keeps running and shows the error.

### Fixes

- Fixed gallery thumbnails sometimes staying blank for files that were just downloaded from the cloud.
- Fixed some icons (`.ico`) failing to open.
- Fixed icons opening in the first size in the file instead of the largest.

### Misc

- A bunch of refactors.

## 1.21.0 - 2026-12-21

### New

- Playback controls for animated images: play/pause, step through frames and a seek bar. Seeking and stepping back only work if the whole animation fits in the frame cache.
- Added commands: zoom in, zoom out, gallery filter focus, close window
- The image info panel shows the color profile and file comments. Click a row to copy its value.
- Optional setting for `Escape` to close the window
- Reset shortcuts to defaults, either all of them in the settings or one command at a time in the command palette.

### Improvements

- Image previews show up sooner when launching the app with an image.
- Animations that fit in the frame cache are decoded only once instead of on every loop.
- The status panel shows the image's position in the folder, and uses two columns.
- The toolbar highlights whether the image is at fit or 1:1.
- Long file names are trimmed in the middle, so the end stays visible.
- The gallery footer shows the folder size.
- Restyled toasts, which no longer cover the gallery.
- The performance overlay shows cache usage, image load timings and folder scan time.

### Fixes

- Fixed multiple windows overwriting each other's saved folder sorting.
- Fixed shortcuts also typing their character into a text field they open.
- Fixed `Tab` not working as a custom shortcut.
- Fixed the same shortcut being assigned to multiple commands.
- Fixed colors in the Dracula and Rosé Pine themes.

## 1.20.0 - 2026-12-12

### New

- SVG support (supports only a [subset of SVG features](https://learn.microsoft.com/en-us/windows/win32/direct2d/svg-support)). Rendered through the tile system on worker threads so zooming in stays sharp.
- ICC profile support. Embedded profiles are converted to sRGB while decoding.

### Improvements

- Images render sharper, since they're now placed on whole pixels instead of depending on their subpixel position.
- The zoomed-out preview for large tiled images is downscaled with cubic filtering instead of linear.
- Tile decoders stay open on worker threads across pan and zoom instead of reopening the file each time.
- Static image files up to 64 MB are read into memory before WIC decodes them (files up to 4 MB even before parsing the header, avoiding codecs like JXL doing lots of tiny reads on network shares).
- Preloading now starts as soon as the displayed image is read from disk (instead of waiting for it to finish decoding and uploading), and decodes across 6 workers instead of 2 while keeping disk reads capped at 2.
- Cached images are released after the window is 30 seconds in the background.
- Software rendering (WARP) skips offscreen cubic resampling and preview blur.

### Fixes

- Fixed seams between tiles of large images by disabling edge anti-aliasing when drawing tiles.
- Fixed translucent areas of large images darkening while tiles load, since each region is now drawn from a single detail level instead of overlapping them.

### Misc

- Refactored image loading around separate formats and presenters (still, animated, tiled), which is how SVG fits in.
- Added benchmarks for image loading, decoding, and UI frames.
- A bunch of other refactors and smaller perf improvements you most likely won't notice.

## 1.19.0 - 2026-12-08

### Improvements

- New animations for tabs (opening, closing, dragging, preview), context menus and scrollbars.
- Command palette search supports multiple words.
- Keyboard navigation in the command palette and settings scrolls earlier, so the next item stays visible.

### Fixes

- Fixed the resized image preview not fitting at display scaling other than 100%.
- Text fields now receive typed keys instead of triggering shortcuts.
- Fixed a missing highlight when selecting some controls.

### Misc

- Smaller executable.
- A bunch of refactors.
- Smaller perf improvements and changes you most likely won't notice.

## 1.18.0 - 2026-11-28

### Improvements

- Image info can be toggled per pane.
- Toolbar buttons wrap to a new line when they don't fit.
- The window position is restored correctly on secondary monitors.
- Added a minimum window size.
- Faster GIF decoding.
- Smoother panning and zooming in large tiled images.
- Images stay loaded when the graphics device changes.
- New and deleted files are picked up before moving to the next image.
- Fewer unnecessary redraws.

### Misc

- Updated to .NET 11.
- Now available on winget.

## 1.17.0 - 2026-10-31

### Features

- Switch images with the mouse wheel.
- Bind actions to the mouse back/forward buttons.
- Sort folders by file type.

### Improvements

- Spring-based animations.
- Larger scroll steps.

### Misc

- Now available on the [Microsoft Store](https://apps.microsoft.com/detail/9NK0CD6F9MH6).

## 1.16.0 - 2026-10-29

### Improvements

- Skip redrawing parts of the UI that are clipped out of view.

### Fixes

- Fix the scrollbar not redrawing when scrolling with the mouse wheel.

### Misc

- Preparation for Microsoft Store version.

## 1.15.0 - 2026-10-25

### New features

- Persist per-folder sorting including recursive inheritance (when you change a sort in the flattened view).

### Improvements

- Name sorting uses natural order.

### Fixes

- Fix tiling limit being based on the startup WARP device.
- Fix status panel not redrawing on status changes.
- Fix the UI not redrawing on theme changes.

## 1.14.1 - 2026-10-23

Fixed synced zoom/pan not redrawing other image panes.

## 1.14.0 - 2026-10-22

### New features

- Image info panel in the status pill.
- Command for maximizing a pane.
- Redraw regions debug view (Shift+F3).

### Improvements

- Redraw only parts that changed, instead of the whole window.
- No longer re-rendering while waiting for delays (tooltip, tab preview, toasts, ..)
- The gallery centers on the current image when a folder is opened.
- Large images switch to tiles once they exceed half the image cache, instead of at a fixed 128 MB.
- More reliable browsing direction for preloading, judged from the old and new position in the folder, instead of relying on just the prev/next commands.

## 1.13.0 - 2026-10-15

### New features

- Per-tab sorting and file name filter in the gallery.
- Button in the pane toolbar for toggling synced zoom and pan.

### Improvements

- Every image passed on the command line gets opened, not just the first one.
- Deleting the current image moves to the next one.
- Lower memory usage, especially at startup: large temporary pixel buffers are freed right away instead of waiting for GC.
- Ignore a saved window position that's off every monitor.
- A settings save that failed is retried on exit.
- Logging to file keeps working after a failed write.
- Fix uninstall cleanup failing on paths with spaces.

### Code

- Removed duplicate tests and dead code.

## 1.12.1 - 2026-10-07

### Fixes

- The system title bar no longer shows above the app's own title bar until the window is resized.
- The window no longer jumps when it opens maximized with Windows animation effects enabled.

Both issues introduced by the custom title bar.

## 1.12.0 - 2026-10-07

### New features

- Custom title bar with the tabs and app menu (saves some vertical space).
- Settings for how many images to preload ahead and how much VRAM loaded images may use.
- Check for updates automatically once a day.

### Improvements

- GPU upload is done off the window thread (should remove animation stutter when an image is loaded)
- Open each image file once for both its header and its pixels
- Fix preloading not evicting old images from cache (images would stop preloading once cache was filled)
- Large images fill missing tiles with sharper tiles from other zoom levels instead of falling back to the low res preview.
- The active pane is shown by dimming the other panes' tab strips instead of an outline around the pane.
- Improved animation when closing panes (only animates a bitmap preview, so the other panes can get resized right away instead of waiting for the animation to finish).
- Modals slide in from the bottom of the window
- UI/UX polish in the settings panel.
- Copying an image to the clipboard no longer blocks the UI.
- File action shortcuts run once per key press instead of repeating while held.
- Settings are saved once changes settle instead of on every change.

### Code

- All images load through one pipeline that dedupes, prioritizes, cancels and caches requests.
- Switch from CRLF to LF line endings.
- A bunch of misc refactors.

## 1.11.0 - 2026-10-01

### New features

- Rotate (`L` / `R`) and flip (`H` / `V`) commands.
- Synced zoom and pan across panes with the "Toggle synced zoom and pan" command.
- The command palette can be opened from the tab and image right-click menus, and from a button on the empty start screen.

### Improvements

- EXIF orientation is applied on the GPU while drawing, so rotated photos are no longer rotated on the CPU after decoding.
- Tabs showing the same folder share one folder scan and watcher. Folder paths ending with a slash are treated as the same folder.

### Code

- The UI framework moved into its own `Dameview.UI` project, and `Dameview.Core` is now `Dameview.Model`. The viewer and the installer share Direct2D and clock hosting through `UiHost`.
- Panels are laid out declaratively with margins, alignment, surfaces, and fill stacks, instead of rectangles computed by hand (well, most of them).
- The viewport API uses sizes, points, and vectors throughout, with operators for the math. The zoom, fit and actual-size animations are combined into a single move, and animator state is grouped into one record per animation.

## 1.10.0 - 2026-09-29

### New features

- Right-click menus on the image, gallery thumbnails and tabs.
- Include images from subfolders with the new toggle in the gallery footer or the "Toggle flatten folder" command.
- The gallery footer shows the image count and how long the folder took to scan, with a button to scroll back to the current image.
- Open a folder by dropping it on the window or passing it on the command line.
- Tooltips on buttons, and full file names on gallery thumbnails.

### Improvements

- Tabs shrink to fit the strip, the new tab button sits right after the last tab, and tab width and the selection highlight animate.
- Saving settings keeps comments and unknown keys in the settings file.

## 1.9.0 - 2026-09-27

### New features

- New commands in the command palette: copy file path (`Ctrl+Shift+C`), copy file, show in folder, open with, show file properties, delete file (`Ctrl+Delete`), open settings and logs folder.
- Silent install and uninstall with `--install --silent` and `--uninstall --silent`, in preparation for winget.

### Improvements

- Commands that can't run right now, such as image commands with no image open, are greyed out and listed last in the command palette. Their shortcuts can still be edited.
- Delete and Backspace can be recorded as shortcuts, and clicking anywhere else cancels recording.
- Uninstalling while Dameview is running is refused instead of leaving files behind.
- The installed program now shows a publisher in Installed apps.
- Animations keep their playback position when rendering switches from WARP to the GPU.

## 1.8.1 - 2026-09-26

### New features

- Add animated WebP and JXL support.

### Improvements

- Updates now move the previous version aside before installing the new one, avoiding failures when Windows still has the old executable in use.
- Folder monitoring starts off the UI thread, which should improve launch time if I/O is slow.
- Hover states clear when the pointer leaves the window (e.g. tab highlight and toolbar visibility).

## 1.7.0 - 2026-09-23

### New features

- Show or hide the gallery with `Ctrl+G`, or with "Toggle gallery" in the command palette. It slides in and out from its edge, and stays in sync with the setting.
- Dragging a tab or image now previews where it will land, with a thumbnail following the pointer.
- The command palette's filter box supports selecting text, jumping by word with `Ctrl+Left` and `Ctrl+Right`, and copy, cut, and paste.

### Improvements

- Modals, toggles, the pane toolbar and status bar, and command palette rows animate in and out instead of appearing at once. The text caret glides as it moves.
- A resized gallery keeps its size when any other setting changes.
- Duplicating or splitting a tab while its next image is still loading now opens that image rather than the previous one.

## 1.6.0 - 2026-09-22

### Improvements

- Startup is about 3x faster, from over 300 ms to about 100 ms. The window now opens with software rendering and switches to the GPU once its driver has loaded.
- Images switch to linear interpolation while resizing panes and dragging splitters to improve performance.
- Scrolling the gallery with the mouse wheel now moves at the same speed whether it's vertical or horizontal.
- Fix a shortcut repeating when reassigned to the command it already belonged to.
- The performance overlay now shows video memory, RAM and managed heap usage, and breaks frame time down into update, layout, and draw.

## 1.5.0 - 2026-09-20

### New features

- Open an image through the Windows file picker with `Ctrl+O`, or from the button on the start screen.
- Messages now appear as toasts in the corner, including failures that were previously silent.

### Improvements

- Panes are balanced when one closes, not only when splitting. The setting is now "Balance panes automatically".
- The start screen no longer shows a tab strip until something is open.
- The pane toolbar no longer appears on its own when an image opens or when the settings panel closes.

## 1.4.0 - 2026-09-20

### New features

- Rebind any keyboard shortcut from the command palette.
- Reopen a closed tab with `Ctrl+Shift+T`.
- Toggle between fit and actual size with `Z`.
- Performance overlay toggled with `F3`.
- Option to balance pane sizes when splitting.

### Improvements

- Dropped files now open in the pane or tab you drop them onto, the same as dragging within the app.
- Each pane has its own toolbar, which appears on hover without focusing the pane first.
- Navigating by holding the arrow keys is faster.
- Zooming beyond 100% uses lower sharpness to prevent halos around edges.
- An invalid value in the settings file now falls back to its default instead of discarding every other setting.
- Opening an image in single-instance mode focuses the new tab.
- Fix the pane toolbar appearing after closing the settings panel.

## 1.3.0 - 2026-09-15

### New features

- Option to run the app to run in single-instance mode (opens images in new tabs in the already-open window).

### Improvements

- Lower executable size by 500 kB.
- Fix updater not removing temporary installation files.

## 1.2.0 - 2026-09-15

### New features

- Copy the current image to the clipboard with `Ctrl+C`.
- Toggle fullscreen with `F11` or `Ctrl+F`.
- Choose the gallery position, or disable it entirely.
- Added configurable diagnostic logging.

### Improvements

- Gallery resizing is smoother.
- Thumbnail caching now uses the GPU.
- The status panel is smaller, appears on hover, and includes file size.

## 1.1.0 - 2026-09-11

### New features

- Thumbnail previews are now blurred and cross-fade smoothly into the fully decoded image.

### Improvements

- Images and gallery thumbnails now use high-quality cubic interpolation.
- Preview dimensions and orientation are determined before the full image finishes loading.
- Focus moves immediately when closing a pane.

## 1.0.0 - 2026-09-10

### New features

- Drag tabs or gallery thumbnails onto a pane to split left, right, up, or down.
- Added commands to equalize panes and optimize the pane layout.
- Added keyboard shortcuts for splitting panes.
- Added a theme setting for the control surface.

### Improvements

- Pane ratio changes are now animated.
- Borders are drawn more crisply.
- Refined the installer UI.

## 0.11.0 - 2026-09-10

### New features

- Added a command palette.
- Added Ctrl+T for a new tab and Ctrl+Comma for settings.
- Added settings for gallery thumbnail size and animations.

### Improvements

- Pane closing is now animated.
- Keyboard navigation keeps the selected gallery item centered.
- The gallery width is remembered between sessions.

## 0.10.0 - 2026-09-10

### New features

- Split the workspace right or down to view multiple panes.
- Added an in-app update checker and updater.
- Installed copies register supported image formats with Windows.

### Improvements

- Pane opening is animated.
- The tab strip remains visible even when a pane has only one tab.

## 0.9.0 - 2026-09-09

### New features

- Added image previews when hovering over tabs.
- Added a built-in installer and uninstaller.

### Improvements

- Each tab now remembers its gallery scroll position and selection.
- Thumbnail previews use the source image dimensions for a more stable transition to the full image.
- Windows now handles the cursor correctly over the title bar.

## 0.8.0 - 2026-09-08

### New features

- Added tabs.
- Middle-click a tab to close it.

### Performance

- Image loading and caching are shared across tabs.

### Fixes

- Restored the missing application icon.

## 0.7.0 - 2026-09-07

### New features

- The gallery now refreshes automatically when files in the folder change.
- Middle-click a gallery item to open it in a new Dameview window.
- Added more themes.

### Improvements

- Settings are now stored in a simple INI file.

## 0.6.0 - 2026-09-06

### Performance

- Added tiled rendering for large images.
- Images are now cached on the GPU for faster redisplay.

## 0.5.0 - 2026-09-06

### Improvements

- Refined the UI and added an animated dropdown panel.
- Dropdown actions now respond on mouse down for a snappier feel.

### Performance

- Improved gallery performance.
- Reduced the executable size.

### Fixes

- Fixed excessive viewport panning velocity.
- A simple click on the image is no longer mistaken for a pan.

## 0.4.0 - 2026-09-06

### New features

- Added a responsive gallery with smooth scrolling and a scrollbar.
- Added split view for viewing images side by side.
- Added Ctrl+W to close the application.

### Improvements

- Moved the toolbar to the top and refreshed the UI.
- Added appropriate cursor feedback throughout the interface.
- Added a birb to the empty state.

## 0.3.0 - 2026-09-05

### New features

- Added animated GIF support.
- Images now respect EXIF orientation.
- Window size, position, and maximized state are remembered.

### Fixes

- Removed the white flash shown while opening the application.
- Improved rendering while resizing the window.
- Animated images no longer use static thumbnail previews.

## 0.2.0 - 2026-09-05

### New features

- Added a settings panel with persistent settings.
- The window title now shows the current file name.

### Improvements

- Integrated the title bar with Dameview's styling and application icon.
- Smoothed transitions between fit-to-window and 1:1 views.

## 0.1.0 - 2026-09-05

### New features

- View images with smooth zooming and panning.
- Navigate using the toolbar and see image details in the status bar.
- See a Windows thumbnail preview while the full image loads.

### Performance

- Images load in the background, with caching and preloading for faster navigation.

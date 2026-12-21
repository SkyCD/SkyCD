# Motion Detector

Install **Motion Detector** from the marketplace. Its source, tests, translations, and package builds
are maintained in the [Motion Detector repository](https://github.com/SkyCD/SkyCD.Plugin.Feature.MotionDetector).
Each marketplace package contains the native libraries for one platform. The [v3.0.0 release](https://github.com/SkyCD/SkyCD.Plugin.Feature.MotionDetector/releases/tag/v3.0.0)
currently publishes packages for Windows x64, Linux x64 and macOS ARM64. These are the installable
targets available from the release.

Windows ARM64, Linux ARM64 and macOS x64 still need runtime validation before packages are published.
A runtime library that cannot load — for example on a Linux host without the GTK 3 stack OpenCV's
highgui needs — degrades to the inline "OpenCV runtime could not be loaded" message instead of failing
plugin discovery.

## Capture source

The plugin contributes a source type to **Add to List** through `ILiveSourceCapability`. The source
is available while the plugin is enabled. SkyCD registers each saved capture folder
when its catalog opens and unregisters it when the catalog closes or the plugin
is disabled. Each registered folder runs one capture loop.

The dialog panel collects, top to bottom:

- capture provider and source type: File, Local device, JPEG URL, MJPEG URL, MMS Stream;
- the location field that the kind needs (file picker, webcam picker or URL box);
- **Preview**, which opens a dialog showing one frame with the detector overlay;
- a physical destination folder, required and always absolute;
- an optional source label.

Each capture source is configured on a catalog folder. SkyCD registers the folder with Motion Detector through
`ILiveSourceCapability`. The plugin identifies the folder when constructing the catalog item.

Motion Detector writes frames into the configured physical destination and registers them with
`ICatalog.Items.UpsertAsync`. SkyCD updates the catalog hierarchy and ancestor sizes and refreshes the browser.

## Detectors

Options → **Motion detector** selects one detector for every source, using the scientific names:

| Detector | Parameters |
| --- | --- |
| Frame difference | threshold, minimum area |
| Running average | threshold, learning rate, minimum area |
| Mixture of Gaussians - MOG2 | history, variance threshold, learning rate, minimum area |
| Mixture of Gaussians - KNN | history, distance threshold, learning rate, minimum area |
| Optical flow - Farnebäck | magnitude threshold, minimum area |
| Edge change ratio | Canny low/high, change percent, minimum area |
| Perceptual difference | difference percent |

Detection runs in-process with OpenCvSharp (Apache-2.0). Changing the detector restarts running sources; the
change is stored next to the sources and applies to sources without an override.

## Metadata queue

Every imported capture is queued durably in the open catalog (`capture_metadata_queue`, one marker per entry
id). Extraction runs on a background task through the media pipeline, reports progress on the status bar,
and never blocks the dialog or shows a modal. A marker is de-duplicated by entry id, drains oldest first, and
survives a restart; a file that is still flushing is retried a bounded number of times before the marker is
dropped. Captures imported while the media services have no providers stay queued until extraction can run.

## Failure behaviour

Preview, device enumeration and stream opening degrade gracefully with an inline message in the dialog; a
missing destination, unreadable source or unavailable catalog is reported on the status bar without stopping
the other sources.

# Apple silicon receiver smoke test

Copy MetalCheck.cs to Assets/Editor in an isolated copy of the project.
Run Unity on an Apple silicon Mac with the project path and the flags
`-batchmode -buildTarget StandaloneOSX -force-metal -executeMethod MetalCheck.Run -quit`.
Graphics and NDI discovery must be available. The test creates a temporary
NDI color source, which may be visible to other receivers on the LAN.

The test sends alternating black and white UYVY frames with metadata
through the actual NDI sender and receiver. It stages the Metal render
texture in readable RGBA and waits for GPU readback every eight frames.
It checks RGB every 32 pixels on every row against the frame metadata.
Expect a zero exit status, no GPU readback errors and `MetalCheck PASS`.

Unity 6000.7.0f1 on Apple M5 Max passed 32 frames at 1280×720, 120 frames
at 1920×1080 and another 32 frames at 1280×720. This checks sampled pixel
integrity and resolution changes. It does not measure panel scanout,
sustained throughput or the speedup relative to a static buffer.

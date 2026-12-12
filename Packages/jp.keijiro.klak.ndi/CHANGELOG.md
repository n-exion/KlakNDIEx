# Changelog

All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](http://keepachangelog.com/en/1.0.0/)
and this project adheres to [Semantic Versioning](http://semver.org/spec/v2.0.0.html).

## [Unreleased]

### Added

- Opt-in Android low-latency Wi-Fi lock for foreground playback.
- AURA audio parameter search with a separate validation pass and an
  optional network adapter selection for the test sender.
- Optional adaptive audio buffering with a configurable minimum and a
  live target readout. The fixed pre-roll remains the default.
- Paired audio/video timing and repeatable Android audio trials.
- Runtime controls for video queue tolerance and audio pre-roll, decoded
  and skipped frame counters, and IP-assisted source discovery.
- Android receiver sample and macOS 1080p60 stereo test sender.
- Optional NDI audio playback through a Unity Audio Source with adaptive
  resampling and a bounded jitter buffer.

### Changed

- Skip queued video frames before decoding to reduce latency under load.
- Optimize video uploads on Apple silicon Macs using Metal.
- Copy aligned stereo audio blocks directly when resampling is unnecessary.

### Fixed

- Protect finder-owned source data during discovery changes and free
  pending video frames on capture errors.
- Count each audio underrun once and update the buffer target immediately.
- Guard Android Wi-Fi setup when the activity or service is unavailable.
- Validate probe pulse timing and reject incomplete measurement logs.

## [2.1.6] - 2025-12-07

### Fixed

- Replaced obsolete shader property utilities with Unity 6.3-compatible API
  usage.

## [2.1.5] - 2025-09-16

### Changed

- Updated NDI SDK binaries to v6.2.1.0.
- Refreshed included license files.

## [2.1.4] - 2025-02-07

### Changed

- Updated NDI SDK binaries to v6.1.1.
- Updated installation documentation.

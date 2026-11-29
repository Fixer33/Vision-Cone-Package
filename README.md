# Vision Cone (`com.fixer33.vision-cone`)

Top-down view cone with occlusion for stealth / horror games: actors and items are drawn only inside the cone (or a small circle around the viewer) and only when no occluder is between the eye and them. Optional URP renderer feature dims everything outside the visible area. Batched `RaycastCommand` jobs and Burst for the cone math.

Requires Unity 6000.3+, `com.unity.burst`, `com.unity.collections`, `com.unity.mathematics`. The URP renderer feature compiles only when `com.unity.render-pipelines.universal` 17.0+ is installed.

## Installation

Package Manager → **+** → **Install package from git URL...** → `https://github.com/Fixer33/VisionConePackage.git` (or through `com.fixer33.package-installer`).

## Documentation

- [Usage Guide](Documentation/Usage%20Guide.md) - setup and examples
- [Package Description](Documentation/Package%20Description.md) - purpose, rules and public API

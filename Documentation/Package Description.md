# com.fixer33.vision-cone - Package Description

| | |
|---|---|
| Package name | `com.fixer33.vision-cone` |
| Version | 0.3.0 |
| Minimum Unity | 6000.3 |
| Root namespace | `Fixer33.VisionCone` (URP part: `Fixer33.VisionCone.URP`) |
| Dependencies | com.unity.burst, com.unity.collections, com.unity.mathematics. URP is optional: the `Fixer33.VisionCone.URP` assembly compiles only when com.unity.render-pipelines.universal 17.0+ is installed |

## 1. Purpose
Top-down "you see only what your character sees": a view cone in the aim direction plus a small circle around the viewer. Actors and items (enemies, characters, pickups) are visible only inside the cone or the circle and only when no wall is between the eye and them; the environment stays drawn. The package also produces the visible-area mesh so a GPU pass can dim and desaturate everything outside it.

## 2. Behaviour rules
- **Geometry is flat (XZ).** Cone angle is the FULL opening angle (90 = 45 degrees to each side of `Direction`). `ViewDistance` and `NearRadius` are flat distances from the source.
- **A sample point is visible** when it is inside the cone (angle within half of `ConeAngle`, flat distance <= `ViewDistance`) OR inside `NearRadius` regardless of angle (so an enemy directly behind the viewer is seen), AND no collider on `VisionConfig.Occluders` lies on the segment from the eye (`position + up * EyeHeight`) to the point. The near circle does not see through occluders.
- **A target is visible** when ANY of its `SamplePoints` is visible (default: pivot and one meter up), or while any `ForceVisible` key is held (force overrides cone, distance and occluders).
- **`IsVisible` starts false** and only changes through evaluation or force keys; `VisibilityChanged(bool)` fires only when the value changes. Force keys take effect at once (no tick needed); each distinct key counts once.
- **`ToggleRenderers = true`** (default): child renderers are disabled while not visible and enabled while visible. In Play Mode they are hidden as soon as the target is enabled (no flash before the first evaluation); in edit mode only an evaluation touches them, so scenes and prefabs are never saved with hidden renderers. Only renderers that were enabled get hidden, and only those are re-enabled; disabling the component re-enables what it hid. `false`: renderers are never touched (renderers this component already hid are re-enabled when it is switched off; game code reacts to `VisibilityChanged` itself).
- **Non-occluder colliders** (layers outside `Occluders`) never block.
- **Low occluders** (`MinOccluderHeight > 0`): an occluder collider whose top (`bounds.max.y`) is at most `MinOccluderHeight` above the viewer's feet (the source transform Y) does not block target rays, mesh rays, `CanSee` or `CastOccluders`; the viewer looks over it. The top counts, not the size (a 1 m pane hanging from 1 to 2 m still blocks with a limit of 1.4). 0 = every occluder blocks (default).
- **See-through occluders:** a collider whose own GameObject has an enabled `SeeThroughOccluder` never blocks vision (a door with windows); it still blocks movement and every other physics query. Children are not affected.
- **Filtered rays:** while a filter is active (`MinOccluderHeight > 0` or any `SeeThroughOccluder` enabled) each ray reads up to `MaxHitsPerRay` hits and the NEAREST BLOCKING one counts (an occluder behind a low one still blocks). Unity does not document which hits a full list keeps, so a ray that fills all `MaxHitsPerRay` slots (or the 32-hit buffer of `CastOccluders`) is cast again synchronously from just past its farthest hit, at most 4 more times (0.2.1); if those run out it counts as blocked there (conservative: never sees through a wall). Without a filter every ray reads one hit, as before.
- **Targets** are listed in `VisibilityTarget.All` while enabled; disabled, deactivated or destroyed targets leave the list and are no longer evaluated.
- **Timing:** with `AutoTick` (Play Mode only) `VisionSystem.LateUpdate` (execution order 1000) first completes and applies the batch scheduled one frame earlier, then schedules the next one; the raycast jobs run on worker threads during rendering (results one frame late, no stall). `Tick()` evaluates and completes synchronously (tests, scripted checks). `TargetsPerFrame > 0` caps targets evaluated per tick, round-robin; the rest keep their last state. 0 = all.
- **Mesh:** `VisionSource.VisibleAreaMesh` is one closed triangle fan in world space at the source's ground height (transform Y), centre vertex first: `MeshRayCount` rays across the cone (view distance), then rays every 7.5 degrees around the back (near radius), all cast horizontally from the eye and clipped at the first blocking occluder. It never extends past an occluder in front of the source. Rebuilt on every tick from the same raycast batch as the targets; `Updated` fires after. Draw it with an identity matrix.
- Never references game code. Layers, tags and prefabs come in through `VisionConfig` and components.

## 3. Public API

```csharp
namespace Fixer33.VisionCone
{
    public sealed class VisionConfig : ScriptableObject
    {
        public float ConeAngle;        // full angle, degrees (default 90)
        public float ViewDistance;     // default 12
        public float NearRadius;       // default 2, 0 disables the circle
        public LayerMask Occluders;    // layers that block sight
        public float EyeHeight;        // default 1
        public int MeshRayCount;       // default 90
        public int TargetsPerFrame;    // default 0 = all
        public float MinOccluderHeight;  // 0.2.0: low-occluder limit above the viewer's feet, default 0 = off
        public int MaxHitsPerRay;        // 0.2.0: hits read per ray while a filter is active, default 8 (2-32)
        public bool HasOccluderFilter { get; }                     // 0.2.0: MinOccluderHeight > 0 or any SeeThroughOccluder enabled
        public bool IsBlocking(Collider collider, float groundY);  // 0.2.0: the occluder rule for one collider (main thread)
        public static VisionConfig Create(float coneAngle = 90f, float viewDistance = 12f, float nearRadius = 2f,
            LayerMask? occluders = null, float eyeHeight = 1f, int meshRayCount = 90, int targetsPerFrame = 0,
            float minOccluderHeight = 0f); // ADDITION: config in code
    }

    public sealed class SeeThroughOccluder : MonoBehaviour  // 0.2.0: colliders on this GameObject never block vision
    {
        public static int EnabledCount { get; }
        public static bool IsSeeThrough(Collider collider);
    }

    public sealed class VisionSource : MonoBehaviour
    {
        public VisionConfig Config { get; set; }
        public Vector3 Direction { get; set; }       // flat, normalized on set; default transform forward
        public Vector3 EyePosition { get; }          // ADDITION
        public bool CanSee(Vector3 worldPoint);      // synchronous, one physics raycast
        public Mesh VisibleAreaMesh { get; }
        public event Action Updated;
        public void UpdateVisibleArea();             // ADDITION: synchronous rebuild for a source WITHOUT a system (a system builds the mesh from its own batch)
        public static void BeginCastGroup();   // 0.2.1: CastOccluders calls until EndCastGroup share one verdict per collider (a fan of rays in one frame)
        public static void EndCastGroup();
        public bool CastOccluders(Vector3 origin, Vector3 direction, float maxDistance, out float distance); // 0.2.0: one ray with the occluder rule (light pools, game rays); no allocations
    }

    public sealed class VisibilityTarget : MonoBehaviour
    {
        public static IReadOnlyList<VisibilityTarget> All { get; }
        public bool IsVisible { get; }
        public Vector3[] SamplePoints { get; set; }  // local space
        public bool ToggleRenderers { get; set; }    // default true
        public void ForceVisible(object key);
        public void ReleaseForceVisible(object key);
        public void ResetVisibility(); // releases all keys, IsVisible false, renderers hidden (pooled object starting a new life)
        public event Action<bool> VisibilityChanged;
    }

    public sealed class VisionSystem : MonoBehaviour
    {
        public bool AutoTick { get; set; }           // default true
        public VisionSource Source { get; }          // ADDITION
        public void SetSource(VisionSource source);
        public void Tick();                          // synchronous
    }
}

namespace Fixer33.VisionCone.URP   // optional assembly
{
    public sealed class VisionMaskFeature : ScriptableRendererFeature
    {
        public float OutsideBrightness;              // default 0.15
        public float OutsideSaturation;              // default 0.1
        public RenderPassEvent PassEvent;
        public int MaskResolution;                   // 0.2.0: texels on the long side of the top-down mask, default 1024 (replaces MaskDownsample)
        public float WallBias;                       // 0.2.0: metres a pixel moves along its surface normal before the mask test, default 0.3
        public float FootprintMargin;                // 0.2.0: metres added around the ground the camera sees for the mask region, default 6
        public const string ShaderName;              // ADDITION: "Hidden/Fixer33/VisionCone/VisionMask"
        public static VisionSource Source { get; set; } // game code sets it at runtime
        public static Mesh ExtraAreaMesh { get; set; }  // ADDITION: optional extra world-space area drawn into the mask (light pools); null = none
    }
}
```

Additions beyond the original plan: `VisionConfig.Create`, `VisionSource.EyePosition`, `VisionSource.UpdateVisibleArea`, `VisionSystem.Source`, `VisionMaskFeature` settings fields (`MaskDownsample`, `ShaderName`) and static `Source` and `ExtraAreaMesh`. There is no `Register`: targets register themselves in `VisibilityTarget.All`.

`VisibilityTarget`, `VisionSource` and `VisionSystem` are `[ExecuteAlways]` so registration and native-array disposal also work in edit mode (EditMode tests); `AutoTick` still only runs in Play Mode. Setting `SamplePoints = null` restores the default; an empty array means visible only while forced.

## 4. Performance (as built)
- **Per tick:** sample points are gathered on the main thread (one `localToWorldMatrix` per target), then `PrepareRaysJob` (Burst, run on the main thread, microseconds) builds the mesh rays and runs the cone / near-circle test for every point; only survivors get a `RaycastCommand`. Mesh rays and target rays go into ONE `RaycastCommand.ScheduleBatch` (maxHits 1, `QueryParameters(Occluders, hitTriggers: Ignore)`, the source scene's `PhysicsScene`). A point is visible when its ray hits nothing.
- **Memory:** persistent `NativeArray`s that only grow (doubling), managed slot arrays likewise; no per-frame managed allocations in steady state. Everything is completed and disposed in `OnDisable` / `OnDestroy` of the system and the source. The mesh is created once (`MarkDynamic`, `DontSave`) and only gets new indices when its ray count changes.
- **Measured** (PlayMode test `VisionPerfTests`, Editor, 100 targets x 2 points, 30 occluder boxes, default config): AutoTick main-thread cost about 0.26 ms per frame (complete + apply + schedule; the raycasts run on workers); synchronous `Tick()` about 0.23 ms. Editor numbers include job safety checks.
- **Filter cost** (Editor, synchronous `Tick()`, 100 targets x 2 points, 30 boxes of which 10 low, 120 mesh rays): 0.48 ms without a filter, 0.61 ms with `MinOccluderHeight` set (more hits read, one collider lookup per distinct collider per batch, cached in a dictionary that is cleared, not reallocated). Still no per-frame managed allocations.
- **GPU look (0.2.0):** `VisionMaskFeature` uses the cone-mesh mask (no occlusion in the shader), tested in world space. Pass 1 draws `VisibleAreaMesh` and `ExtraAreaMesh` into a transient R8 TOP-DOWN texture: an orthographic view straight down over the meshes' bounds, cut to the ground plane under the four screen corners plus `FootprintMargin`, square texels, `MaskResolution` on the long side (bilinear, so the edge is soft). Pass 2 is a full-screen blit: it rebuilds each pixel's world position from the camera depth texture (`ConfigureInput(Depth)`), takes a flat-shaded normal from the depth (the shorter neighbour difference per axis, 5 depth loads), moves the point `WallBias` metres along the normal's horizontal part and looks that footprint up in the mask; inside it keeps the colour, outside it applies `OutsideSaturation` and `OutsideBrightness`, into a new texture that becomes the camera color (`requiresIntermediateTexture`). So wall faces at the area edge are lit like the ground in front of them and the far side of a wall stays dark for any camera angle (0.1.0 masked the screen projection of the ground polygon, which dimmed lit wall faces). Transparent surfaces (not in the depth texture) take the footprint of what is behind them. URP 17 RenderGraph API. Shader `URP/Shaders/VisionMask.shader` (`Hidden/Fixer33/VisionCone/VisionMask`), found with `Shader.Find` and kept as a serialized reference on the feature; if a build strips it, add it to Always Included Shaders.
- Gameplay reads only the CPU job results; the GPU only draws.
- With `AutoTick` the raycast jobs are in flight across the next frame's physics step; occluders that move (doors) are seen one frame late.

## 5. Tests
EditMode, in `Tests/Editor`: each rule above (cone, edge angle, near circle, occluder, distance, rotation, force keys, events, renderers, sample points, `TargetsPerFrame`, mesh, layers, registry) and the occluder filter (`OccluderFilterTests`: low vs tall, default off, low in front of a wall, raised short collider, see-through on/off and children, `CanSee`, `CastOccluders`, `IsBlocking`, full hit list). The URP mask is checked by eye (it needs a camera). The "one frame late with AutoTick" rule needs frames and is checked by the PlayMode perf test.

PlayMode, in `Tests/Runtime` (`Fixer33.VisionCone.Tests.Runtime`, `[Category("Perf")]`): `VisionPerfTests` builds 100 targets and 30 occluders, runs AutoTick for 120 frames and reports the average main-thread ms per frame and the synchronous `Tick()` ms in its result message (reads the system's internal timing counters via `InternalsVisibleTo`).

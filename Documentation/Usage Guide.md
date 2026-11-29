# com.fixer33.vision-cone - Usage Guide

Namespace `Fixer33.VisionCone` (URP part: `Fixer33.VisionCone.URP`). Assembly `Fixer33.VisionCone`; the URP assembly `Fixer33.VisionCone.URP` exists only with `com.unity.render-pipelines.universal` 17.0+. Needs `com.unity.burst`, `com.unity.collections`, `com.unity.mathematics` (installed automatically with the package).

Geometry is flat (XZ), made for top-down and isometric views. Rules and public API: [Package Description](Package%20Description.md).

## Setup
1. **Config.** Create a `VisionConfig` (Create > Fixer33 > Vision Cone > Vision Config), or `VisionConfig.Create(...)` in code. Set `Occluders` to the layers of the things that block sight (walls, doors). `ConeAngle` is the full opening angle, `ViewDistance` and `NearRadius` are flat metres, `EyeHeight` is the ray height above the source.
2. **VisionSource** on the viewer (player). Assign `Config`. Set `Direction` every frame from your aim (flat, normalised on set); it defaults to the transform's forward.
3. **VisionSystem** on any object in the scene (one per source). Assign `Source` in the inspector or call `SetSource(source)`. With `AutoTick` (default, Play Mode) it evaluates every target in `LateUpdate`: results are applied one frame later, the raycasts run on worker threads. Set `AutoTick` to false and call `Tick()` for a synchronous evaluation (tests, scripted checks).
4. **VisibilityTarget** on every actor or item that must be visible only inside the cone (enemies, pickups). By default it hides its child renderers while not visible and shows them while visible (`ToggleRenderers`). Turn that off and react to `VisibilityChanged(bool)` to hide things yourself. `SamplePoints` (local space) are the points tested; default is the pivot and one metre up. Visible when any of them is.

```csharp
var source = player.GetComponent<VisionSource>();
source.Config = config;
visionSystem.SetSource(source);

void Update() => source.Direction = aimDirection;       // flat, normalised on set

var target = enemy.GetComponent<VisibilityTarget>();
target.VisibilityChanged += visible => healthBar.SetActive(visible);

target.ForceVisible(this);          // visible regardless of cone and walls while any key is held
target.ReleaseForceVisible(this);
```

`IsVisible` starts false. A target is visible only while it is inside the cone (or the near circle) and no blocking occluder lies between the eye and one of its sample points. The near circle does not see through occluders. A single point can be checked directly with `source.CanSee(worldPoint)` (synchronous, one physics ray).

### Pooled objects
`VisibilityTarget.ResetVisibility()` returns a target to the never-evaluated state: all force keys are released, `IsVisible` is false and its renderers are hidden. Call it when a pooled object starts a new life. Disabled or destroyed targets leave `VisibilityTarget.All` and are no longer evaluated.

### Many targets
`VisionConfig.TargetsPerFrame` caps targets evaluated per tick (round-robin; the rest keep their last state). 0 = all.

## Occluders and filters
Only colliders on the layers in `VisionConfig.Occluders` can block; triggers are ignored.

- **Low occluders.** `MinOccluderHeight` above 0: a collider whose top is at most that high above the viewer's feet (the source's transform Y) does not block; the viewer looks over it (crates, low walls). The top counts, not the size. 0 = everything blocks (default).
- **See-through occluders.** Add `SeeThroughOccluder` to a GameObject: its own colliders never block vision (a door with windows, a fence). They still block movement and all other physics queries. Child objects are not affected.
- **Filtered rays.** While a filter is active (`MinOccluderHeight > 0` or any `SeeThroughOccluder` enabled; `config.HasOccluderFilter`), each ray reads up to `MaxHitsPerRay` hits (default 8, 2-32) and the nearest blocking one counts, so a wall behind a low crate still blocks. If a ray fills every slot it is cast again from past its farthest hit (at most 4 times); if that runs out it counts as blocked.
- `config.IsBlocking(collider, groundY)` answers the rule for one collider (main thread).

Moving occluders (doors) are seen one frame late with `AutoTick`.

### Casting your own rays with the same rule
```csharp
VisionSource.BeginCastGroup();                 // calls until EndCastGroup share one verdict per collider
for (int i = 0; i < rayCount; i++)
    if (source.CastOccluders(origin, dirs[i], radius, out float distance)) { /* blocked at distance */ }
VisionSource.EndCastGroup();
```
`CastOccluders` is allocation-free. Use the group for a fan of rays in one frame (light pools).

## Visible-area mesh
`source.VisibleAreaMesh` is a closed triangle fan in world space at the source's ground height, clipped at blocking occluders, rebuilt on every tick from the same raycast batch (`MeshRayCount` rays across the cone, plus the near circle). Draw it with an identity matrix; `source.Updated` fires after each rebuild. A source without a `VisionSystem` rebuilds it with `UpdateVisibleArea()`.

## URP mask (optional)
Dims and desaturates everything outside the visible area. Compiled only with URP 17.0+ (Unity 6, RenderGraph).

1. Add **Vision Mask Feature** to your URP Renderer asset (Add Renderer Feature). Settings: `OutsideBrightness`, `OutsideSaturation`, `PassEvent`, `MaskResolution` (mask texels on the long side), `WallBias` (metres a pixel moves along its surface normal before the mask test, so wall faces at the area edge stay lit), `FootprintMargin`.
2. At runtime set the viewer: `VisionMaskFeature.Source = visionSource;`. While it is null (or the mesh is empty) the pass does nothing. Preview and reflection cameras are skipped. The feature requests the camera depth texture.
3. Optional: `VisionMaskFeature.ExtraAreaMesh = mesh;` extra world-space triangles (identity matrix) that keep their colour like the visible area, for example light pools of torches. Only drawn while `Source` is set.
4. The feature finds its shader (`Hidden/Fixer33/VisionCone/VisionMask`, `VisionMaskFeature.ShaderName`) with `Shader.Find` and keeps a serialized reference. If a player build strips it, add the shader to **Project Settings > Graphics > Always Included Shaders**.

`Source` and `ExtraAreaMesh` are plain statics: set them when the level starts and clear them when it ends (matters with domain reload disabled).

## Testing
EditMode tests of the package cover the rules, the occluder filter and the mesh. With tests of your own, set `AutoTick` false and call `VisionSystem.Tick()`; `VisibilityTarget`, `VisionSource` and `VisionSystem` are `[ExecuteAlways]`, so they register and dispose in edit mode too.

# Changelog

## [0.3.1] - 2026-12-05

### Added
- The mask shader reads the vertex alpha of the visible-area and `ExtraAreaMesh` meshes as the mask value (a mesh without colors is 1, as before) and blends with Max, so game light pools can feather their edge with a ring of vertices at alpha 0.

## [0.3.0] - 2026-11-30

### Added
- Extracted from a game project into this package; includes all 0.2.x changes below.
- `VisibilityTarget.ResetVisibility()`: back to the never-evaluated state (keys released, renderers hidden), for pooled objects.

## [0.2.1] - 2026-11-29

### Added
- `VisionSource.BeginCastGroup()` / `EndCastGroup()`: the `CastOccluders` calls between them share one blocking verdict per collider (a fan of light-pool rays no longer repeats the bounds and component reads per hit).

### Fixed
- A ray that filled all `MaxHitsPerRay` slots (or the 32-hit buffer of `CastOccluders`) stopped at its nearest hit even when that hit was low or see-through. It is now cast again from just past the farthest hit (at most 4 extra casts, synchronous), so a long row of low colliders no longer hides the wall behind it. If the casts run out, the ray counts as blocked there.

## [0.2.0] - 2026-11-29

### Added
- `VisionMaskFeature.ExtraAreaMesh` (static, optional): extra world-space triangles drawn into the same mask, so game light pools keep their colour outside the cone.
- Occluder filter: `VisionConfig.MinOccluderHeight` (an occluder whose top is at most this above the viewer's feet is looked over), `VisionConfig.MaxHitsPerRay`, `VisionConfig.HasOccluderFilter`, `VisionConfig.IsBlocking(collider, groundY)`, component `SeeThroughOccluder` (colliders on its GameObject never block vision), `VisionSource.CastOccluders`. Applied to target rays, mesh rays and `CanSee`; with a filter the batched RaycastCommand reads several hits per ray and the nearest blocking one counts. EditMode `OccluderFilterTests`.
- `VisionMaskFeature.MaskResolution`, `WallBias`, `FootprintMargin`.

### Changed
- `VisionMaskFeature` masks in world space: the area is drawn into a top-down mask and each pixel's depth-rebuilt position, moved `WallBias` along its surface normal, is tested against it. Wall faces at the edge of the area are no longer dimmed. Needs the camera depth texture (requested by the pass).
- `VisionConfig.Create` takes an optional `minOccluderHeight`.

### Removed
- `VisionMaskFeature.MaskDownsample` (the screen-space mask is gone).

## [0.1.0] - 2026-11-29

### Added
- Contract (`VisionConfig`, `VisionSource`, `VisibilityTarget`, `VisionSystem`, URP `VisionMaskFeature`) and EditMode tests.
- Implementation: Burst `PrepareRaysJob` for the cone / near-circle test and the mesh rays, one batched `RaycastCommand` job per tick for target and mesh rays, persistent native arrays; AutoTick applies the previous frame's batch and schedules the next one in `LateUpdate`.
- `VisibleAreaMesh`: closed world-space triangle fan (cone rays plus near-circle rays every 7.5 degrees), clipped at occluders.
- URP `VisionMaskFeature` (RenderGraph): visible-area mesh drawn into a low-res R8 mask, then a full-screen composite that darkens and desaturates outside it. Shader `Hidden/Fixer33/VisionCone/VisionMask`. New public field `MaskDownsample` and constant `ShaderName`.
- PlayMode perf test `VisionPerfTests` (`Tests/Runtime`, category Perf).

### Changed
- `VisibilityTarget`, `VisionSource` and `VisionSystem` are `[ExecuteAlways]` (registration and disposal in edit mode; AutoTick still Play Mode only).
- `UpdateVisibleArea()` is for a source without a system; a system builds the mesh from its own batch.

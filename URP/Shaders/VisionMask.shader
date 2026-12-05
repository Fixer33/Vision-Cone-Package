// Used by Fixer33.VisionCone.URP.VisionMaskFeature.
// Pass 0 "Mask": draws the world-space visible area (VisibleAreaMesh + ExtraAreaMesh) as 1 into a TOP-DOWN mask:
//   an orthographic view straight down over the area (_VisionMaskVP), so the mask is the ground polygon itself, not its screen projection.
// Pass 1 "Composite": full-screen blit. Each pixel's world position comes from the camera depth; it is moved _VisionParams.z metres
//   along its surface normal (flat XZ part only, so floors and roofs stay put and a wall face steps out into the room or street it faces),
//   and that ground footprint is looked up in the top-down mask. Outside the mask the color is desaturated and darkened.
//   Why: a wall face seen at the edge of the area lies exactly on the polygon edge (the rays stop at it), and its upper part projects on
//   screen beyond the polygon; a screen-space mask therefore dimmed lit walls. The footprint test lights a wall face whose foot is inside
//   the area and keeps the far side of a wall (its normal points away from the area) dark.
Shader "Hidden/Fixer33/VisionCone/VisionMask"
{
    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" }
        ZWrite Off ZTest Always Cull Off Blend Off

        Pass
        {
            Name "Mask"
            // Max blend: overlapping meshes keep the larger value, so a feathered edge (vertex alpha below 1) never cuts into another area drawn over it.
            Blend One One
            BlendOp Max

            HLSLPROGRAM
            #pragma vertex MaskVert
            #pragma fragment MaskFrag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            float4x4 _VisionMaskVP; // top-down GPU view-projection (render-into-texture convention)

            struct MaskAttributes
            {
                float3 positionWS : POSITION; // mesh vertices are already in world space
                half4 color : COLOR;          // alpha = mask value at the vertex (1 when the mesh has no colors: Unity supplies white)
            };

            struct MaskVaryings
            {
                float4 positionCS : SV_POSITION;
                half alpha : TEXCOORD0;
            };

            MaskVaryings MaskVert(MaskAttributes input)
            {
                MaskVaryings output;
                output.positionCS = mul(_VisionMaskVP, float4(input.positionWS, 1.0));
                output.alpha = input.color.a;
                return output;
            }

            half4 MaskFrag(MaskVaryings input) : SV_Target
            {
                return half4(input.alpha, input.alpha, input.alpha, input.alpha);
            }
            ENDHLSL
        }

        Pass
        {
            Name "Composite"

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment CompositeFrag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"

            TEXTURE2D(_VisionMask);
            TEXTURE2D_X_FLOAT(_VisionDepth);
            float4x4 _VisionMaskVP;     // world -> top-down mask clip
            float4x4 _VisionInvVP;      // camera clip (render-into-texture convention) -> world
            float4 _VisionCameraPos;    // xyz = camera position
            float4 _VisionDepthSize;    // xy = 1 / size, zw = size in pixels
            float4 _VisionParams;       // x = outside brightness, y = outside saturation, z = wall bias (m)

            float3 WorldAt(float2 uv)
            {
                uint2 pixel = (uint2)clamp(uv * _VisionDepthSize.zw, 0.0, _VisionDepthSize.zw - 1.0);
                float depth = LOAD_TEXTURE2D_X(_VisionDepth, pixel).r;
                return ComputeWorldSpacePosition(uv, depth, _VisionInvVP);
            }

            half MaskAt(float3 positionWS)
            {
                float2 uv = ComputeNormalizedDeviceCoordinates(positionWS, _VisionMaskVP);
                if (any(uv < 0.0) || any(uv > 1.0))
                    return 0;
                return SAMPLE_TEXTURE2D_LOD(_VisionMask, sampler_LinearClamp, uv, 0).r;
            }

            half4 CompositeFrag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                float2 uv = input.texcoord.xy;
                half4 color = SAMPLE_TEXTURE2D_X_LOD(_BlitTexture, sampler_LinearClamp, uv, _BlitMipLevel);

                // World position and a flat-shaded normal from the depth (the shorter neighbour difference on each axis, so edges
                // between two surfaces do not mix them).
                float3 center = WorldAt(uv);
                float3 right = WorldAt(uv + float2(_VisionDepthSize.x, 0.0)) - center;
                float3 left = center - WorldAt(uv - float2(_VisionDepthSize.x, 0.0));
                float3 up = WorldAt(uv + float2(0.0, _VisionDepthSize.y)) - center;
                float3 down = center - WorldAt(uv - float2(0.0, _VisionDepthSize.y));
                float3 dx = dot(right, right) < dot(left, left) ? right : left;
                float3 dy = dot(up, up) < dot(down, down) ? up : down;
                float3 normal = cross(dy, dx);
                float lengthSq = dot(normal, normal);
                normal = lengthSq > 1e-12 ? normal * rsqrt(lengthSq) : float3(0.0, 1.0, 0.0);
                if (dot(normal, _VisionCameraPos.xyz - center) < 0.0)
                    normal = -normal;

                float3 footprint = center + float3(normal.x, 0.0, normal.z) * _VisionParams.z;
                half mask = MaskAt(footprint);

                half luminance = dot(color.rgb, half3(0.2126, 0.7152, 0.0722));
                half3 outside = lerp(luminance.xxx, color.rgb, (half)_VisionParams.y) * (half)_VisionParams.x;
                return half4(lerp(outside, color.rgb, mask), color.a);
            }
            ENDHLSL
        }
    }
    Fallback Off
}

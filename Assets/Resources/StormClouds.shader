// Moving storm clouds drawn over the normal sky. _Cover 0 = clear sky, 1 = fully overcast.
Shader "Weather/StormClouds"
{
    Properties
    {
        _Cover ("Cloud cover", Range(0,1)) = 0
        _Flash ("Lightning flash", Range(0,1)) = 0
        _Dark ("Dark cloud", Color) = (0.27, 0.29, 0.32, 1)
        _Light ("Light cloud", Color) = (0.50, 0.53, 0.57, 1)
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Geometry+501" "RenderType"="Transparent" }
        Pass
        {
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float _Cover, _Flash;
                float4 _Dark, _Light;
            CBUFFER_END

            struct Varyings { float4 pos : SV_POSITION; float3 dir : TEXCOORD0; };

            Varyings vert(float4 v : POSITION)
            {
                Varyings o;
                float3 world = TransformObjectToWorld(v.xyz);
                o.dir = world - _WorldSpaceCameraPos;
                o.pos = TransformWorldToHClip(world);
                #if UNITY_REVERSED_Z            // behind everything else
                    o.pos.z = o.pos.w * 0.000001;
                #else
                    o.pos.z = o.pos.w * 0.999999;
                #endif
                return o;
            }

            float hash(float2 p)
            {
                p = frac(p * float2(123.34, 456.21));
                p += dot(p, p + 45.32);
                return frac(p.x * p.y);
            }
            float noise(float2 p)
            {
                float2 i = floor(p), f = frac(p);
                f = f * f * (3 - 2 * f);
                return lerp(lerp(hash(i), hash(i + float2(1,0)), f.x),
                            lerp(hash(i + float2(0,1)), hash(i + 1), f.x), f.y);
            }
            float clouds(float2 p)
            {
                float sum = 0, size = 0.5;
                for (int i = 0; i < 5; i++) { sum += noise(p) * size; p = p * 2.03 + 17.1; size *= 0.5; }
                return sum;
            }

            half4 frag(Varyings i) : SV_Target
            {
                float3 d = normalize(i.dir);
                float2 uv = d.xz / (max(d.y, 0) + 0.18) * 1.3;
                float n = clouds(uv + _Time.y * float2(0.020, 0.012));
                n = smoothstep(0.25, 0.75, n * 0.7 + clouds(uv * 0.5 - _Time.y * 0.008) * 0.3);

                float3 col = lerp(_Dark.rgb, _Light.rgb, n);
                col += _Flash * float3(0.45, 0.50, 0.60) * n;
                col = lerp(unity_FogColor.rgb, col, smoothstep(0.0, 0.35, d.y));   // melt into the fog
                return half4(col, saturate(_Cover * 1.6 - (1 - n) * 0.6));
            }
            ENDHLSL
        }
    }
}

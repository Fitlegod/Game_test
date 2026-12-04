Shader "OutOfTime/RoomFog"
{
    Properties
    {
        [PerRendererData] _MainTex ("Texture", 2D) = "white" {}
        [Toggle] _Clearing ("Open clearing", Float) = 0
        [Toggle] _Spill ("Fade at the doorway", Float) = 0
    }

    SubShader
    {
        Tags { "Queue" = "Transparent" "RenderType" = "Transparent" "IgnoreProjector" = "True" }
        Cull Off
        ZWrite Off
        ZTest [unity_GUIZTestMode]
        Blend SrcAlpha OneMinusSrcAlpha

        Pass
        {
            CGPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.0
            #include "UnityCG.cginc"

            float _Clearing;
            float _Spill;
            float _FogTime;

            struct FogVertex
            {
                float4 position : POSITION;
                float2 uv : TEXCOORD0;
                fixed4 color : COLOR;
            };

            struct FogPixel
            {
                float4 position : SV_POSITION;
                float2 uv : TEXCOORD0;
                fixed4 color : COLOR;
            };

            FogPixel Vert(FogVertex input)
            {
                FogPixel output;
                output.position = UnityObjectToClipPos(input.position);
                output.uv = input.uv;
                output.color = input.color;
                return output;
            }

            float Hash(float2 cell)
            {
                float3 scrambled = frac(cell.xyx * 0.1031);
                scrambled += dot(scrambled, scrambled.yzx + 33.33);
                return frac((scrambled.x + scrambled.y) * scrambled.z);
            }

            float Noise(float2 samplePosition)
            {
                float2 cell = floor(samplePosition);
                float2 fraction = frac(samplePosition);
                float2 blend = fraction * fraction * (3.0 - 2.0 * fraction);

                float bottom = lerp(Hash(cell), Hash(cell + float2(1, 0)), blend.x);
                float top = lerp(Hash(cell + float2(0, 1)), Hash(cell + float2(1, 1)), blend.x);
                return lerp(bottom, top, blend.y);
            }

            fixed4 Frag(FogPixel input) : SV_Target
            {
                float2 uv = input.uv;
                float time = _FogTime;
                float2 samplePosition = uv * float2(9.0, 7.0);

                float curl = Noise(samplePosition * 0.55 + time * float2(0.027, -0.049));
                float2 billows = samplePosition + 2.3 * float2(curl, 0.5 - curl);
                float body = 0.70 * Noise(billows + time * float2(-0.15, 0.028));
                body += 0.30 * Noise(billows * 2.1 + time * float2(0.08, -0.115));

                float opacity = lerp(0.78, 0.98, body);
                if (_Clearing > 0.5)
                {
                    float2 fromClearing = (uv - float2(0.5, -0.045)) / float2(0.52, 0.35);
                    float fogBoundary = length(fromClearing) + (body - 0.5) * 0.24;
                    opacity *= smoothstep(0.77, 1.0, fogBoundary);
                }
                if (_Spill > 0.5)
                {
                    float sideFade = 1.0 - smoothstep(0.26, 0.5, abs(uv.x - 0.5));
                    opacity *= sideFade * smoothstep(0.0, 0.70, uv.y + (body - 0.5) * 0.24);
                }

                float accents = smoothstep(0.82, 0.97, Noise(billows * 2.6 + time * float2(0.065, 0.041)));
                accents *= smoothstep(0.48, 0.73, body);
                float smoke = smoothstep(0.19, 0.83, body);
                float3 ink = lerp(float3(0.003, 0.002, 0.006), float3(0.024, 0.020, 0.030), smoke);
                ink = lerp(ink, float3(0.039, 0.011, 0.058), accents);
                return fixed4(ink * input.color.rgb, opacity * input.color.a);
            }
            ENDCG
        }
    }
}

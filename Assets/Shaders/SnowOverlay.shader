Shader "Bunkapoly/SnowOverlay"
{
    // Snow that follows the real shape of a mesh: drawn on a slightly inflated copy of the mesh, only on the faces that look UP.
    // _Amount 0..1 = how much snow has piled up (WeatherFx drives it).
    Properties
    {
        _SnowColor ("Snow Colour", Color) = (0.95, 0.97, 1, 1)
        _Coverage ("How much gets covered at the most (0 = nothing, 1 = every upward face)", Range(0, 1)) = 0.5
        _MinUp ("How flat a face must be to get snow (0 = any slope, 0.9 = only flat tops)", Range(0, 0.95)) = 0.6
        _Patchiness ("Patchiness (0 = even blanket, 1 = broken patches)", Range(0, 1)) = 0.6
        _NoiseScale ("Patch size (bigger = smaller patches)", Float) = 3
        _Inflate ("Thickness (world units)", Float) = 0.01
        _Softness ("Edge softness (bigger = softer snow edges)", Range(0.02, 0.6)) = 0.25
        _Brightness ("Brightness", Range(0.3, 1.5)) = 0.85
        [HideInInspector] _Amount ("Amount (driven by WeatherFx)", Range(0, 1)) = 0
    }
    SubShader
    {
        Tags { "RenderType"="Transparent" "Queue"="Transparent-50" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Name "Snow"
            Tags { "LightMode"="UniversalForward" }
            Cull Back
            ZWrite Off
            ZTest LEqual
            Blend SrcAlpha OneMinusSrcAlpha
            Offset -2, -100

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _SnowColor;
                float _Amount;
                float _Coverage;
                float _Patchiness;
                float _Softness;
                float _Brightness;
                float _MinUp;
                float _Inflate;
                float _NoiseScale;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 positionWS : TEXCOORD0; float3 normalWS : TEXCOORD1; };

            float Hash(float3 p)
            {
                p = frac(p * 0.3183099 + 0.1);
                p *= 17.0;
                return frac(p.x * p.y * p.z * (p.x + p.y + p.z));
            }
            float Noise(float3 x)
            {
                float3 i = floor(x); float3 f = frac(x);
                f = f * f * (3.0 - 2.0 * f);
                return lerp(lerp(lerp(Hash(i + float3(0,0,0)), Hash(i + float3(1,0,0)), f.x),
                                 lerp(Hash(i + float3(0,1,0)), Hash(i + float3(1,1,0)), f.x), f.y),
                            lerp(lerp(Hash(i + float3(0,0,1)), Hash(i + float3(1,0,1)), f.x),
                                 lerp(Hash(i + float3(0,1,1)), Hash(i + float3(1,1,1)), f.x), f.y), f.z);
            }

            Varyings vert(Attributes v)
            {
                Varyings o;
                float3 pWS = TransformObjectToWorld(v.positionOS.xyz);
                float3 nWS = normalize(TransformObjectToWorldNormal(v.normalOS));
                pWS += nWS * _Inflate * saturate(_Amount * 1.5);
                o.positionWS = pWS;
                o.normalWS = nWS;
                o.positionCS = TransformWorldToHClip(pWS);
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                float3 n = normalize(i.normalWS);
                float up = smoothstep(_MinUp, min(_MinUp + 0.3, 1.0), n.y);
                float noise = Noise(i.positionWS * _NoiseScale);
                float v = up * (1.0 - _Patchiness * 0.5 + _Patchiness * noise);
                float thr = 1.5 * (1.0 - _Amount * _Coverage);
                float a = smoothstep(0.0, _Softness, v - thr);
                clip(a - 0.01);

                Light l = GetMainLight();
                float ndl = saturate(dot(n, l.direction));
                half3 ambient = SampleSH(n);
                half3 col = _SnowColor.rgb * (l.color * ndl * 0.75 + ambient * 0.9 + 0.15) * _Brightness;
                return half4(col, a);
            }
            ENDHLSL
        }
    }
}
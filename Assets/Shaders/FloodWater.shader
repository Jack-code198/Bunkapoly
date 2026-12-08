Shader "Bunkapoly/FloodWater"
{
    // Realistic-looking water for URP (tsunami flood): depth colour, refraction, sky reflection, sun glint, ripples, shore + crest foam.
    // Needs in the URP asset:  Depth Texture ON  and  Opaque Texture ON.
    Properties
    {
        _ShallowColor ("Shallow Colour", Color) = (0.30, 0.78, 0.82, 0.55)
        _DeepColor ("Deep Colour", Color) = (0.02, 0.20, 0.36, 1)
        _FoamColor ("Foam Colour", Color) = (0.95, 0.98, 1, 1)
        _DepthDistance ("Depth for full deep colour (world units)", Float) = 1.2
        _FoamDistance ("Shore foam width (world units)", Float) = 0.35
        _RippleScale ("Ripple size (bigger = smaller ripples)", Float) = 0.6
        _RippleSpeed ("Ripple speed", Float) = 1.2
        _NormalStrength ("Ripple strength", Range(0, 2)) = 0.7
        _Refraction ("Refraction", Range(0, 0.15)) = 0.04
        _SpecPower ("Sun glint sharpness", Float) = 220
        _SpecIntensity ("Sun glint strength", Float) = 1.5
        _Reflection ("Sky reflection", Range(0, 1)) = 0.8
        [HideInInspector] _UseRefraction ("Use Opaque Texture", Float) = 1
        [HideInInspector] _UseDepth ("Use Depth Texture", Float) = 1
    }

    SubShader
    {
        Tags { "RenderType"="Transparent" "Queue"="Transparent" "RenderPipeline"="UniversalPipeline" "IgnoreProjector"="True" }

        Pass
        {
            Name "FloodWater"
            Tags { "LightMode"="UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareOpaqueTexture.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _ShallowColor;
                half4 _DeepColor;
                half4 _FoamColor;
                float _DepthDistance;
                float _FoamDistance;
                float _RippleScale;
                float _RippleSpeed;
                float _NormalStrength;
                float _Refraction;
                float _SpecPower;
                float _SpecIntensity;
                float _Reflection;
                float _UseRefraction;
                float _UseDepth;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float4 color      : COLOR;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS   : TEXCOORD1;
                float4 screenPos  : TEXCOORD2;
                float4 color      : COLOR;
            };

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                VertexPositionInputs vp = GetVertexPositionInputs(IN.positionOS.xyz);
                OUT.positionCS = vp.positionCS;
                OUT.positionWS = vp.positionWS;
                OUT.normalWS = TransformObjectToWorldNormal(IN.normalOS);
                OUT.screenPos = ComputeScreenPos(vp.positionCS);
                OUT.color = IN.color;
                return OUT;
            }

            float2 WaveGrad(float2 p, float2 dir, float freq, float speed, float amp, float t)
            {
                dir = normalize(dir);
                float ph = dot(dir, p) * freq + t * speed;
                return dir * (cos(ph) * freq * amp);
            }

            float Hash21(float2 p)
            {
                p = frac(p * float2(123.34, 456.21));
                p += dot(p, p + 45.32);
                return frac(p.x * p.y);
            }

            float VNoise(float2 p)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                float a = Hash21(i);
                float b = Hash21(i + float2(1, 0));
                float c = Hash21(i + float2(0, 1));
                float d = Hash21(i + float2(1, 1));
                return lerp(lerp(a, b, f.x), lerp(c, d, f.x), f.y);
            }

            half4 frag(Varyings IN) : SV_Target
            {
                float3 posWS = IN.positionWS;
                float2 screenUV = IN.screenPos.xy / IN.screenPos.w;
                float surfEye = IN.screenPos.w;

                // how deep is the water here (distance between the water surface and whatever is under it)
                float depthDiff = 3.0 * _DepthDistance;
                if (_UseDepth > 0.5)
                {
                    float raw = SampleSceneDepth(screenUV);
                    float sceneEye = LinearEyeDepth(raw, _ZBufferParams);
                    depthDiff = max(0.0, sceneEye - surfEye);
                }

                // ripples: five crossing waves -> a bumpy normal
                float2 p = posWS.xz * _RippleScale;
                float t = _Time.y * _RippleSpeed;
                float2 g = 0;
                g += WaveGrad(p, float2( 1.0,  0.4), 1.0,  1.0, 0.50, t);
                g += WaveGrad(p, float2(-0.7,  1.0), 1.9,  1.3, 0.30, t);
                g += WaveGrad(p, float2( 0.2, -1.0), 3.4,  1.9, 0.18, t);
                g += WaveGrad(p, float2(-1.0, -0.6), 6.1,  2.6, 0.10, t);
                g += WaveGrad(p, float2( 0.9,  0.9), 11.0, 3.3, 0.05, t);
                float3 baseN = normalize(IN.normalWS);
                float3 N = normalize(baseN + float3(-g.x, 0.0, -g.y) * _NormalStrength);

                float3 V = normalize(GetWorldSpaceViewDir(posWS));

                // colour: shallow -> deep, with the scene seen through the water
                float depthT = saturate(depthDiff / max(0.001, _DepthDistance));
                half3 waterCol = lerp(_ShallowColor.rgb, _DeepColor.rgb, depthT);
                half3 under = waterCol;
                if (_UseRefraction > 0.5)
                {
                    float2 off = N.xz * _Refraction * saturate(depthDiff * 0.6);
                    half3 refr = SampleSceneColor(saturate(screenUV + off));
                    under = lerp(refr * _ShallowColor.rgb * 1.6, waterCol, saturate(depthT * 0.85 + 0.12));
                }

                Light mainLight = GetMainLight();
                half sunDiff = saturate(dot(N, mainLight.direction));
                under *= lerp(0.7, 1.1, sunDiff);

                // sky reflection (stronger at glancing angles) + sun glint
                float fres = 0.04 + pow(1.0 - saturate(dot(N, V)), 4.0) * _Reflection;
                float3 R = reflect(-V, N);
                half3 env = GlossyEnvironmentReflection(R, 0.08, 1.0);
                half3 col = lerp(under, env, saturate(fres));
                float3 H = normalize(mainLight.direction + V);
                float spec = pow(saturate(dot(N, H)), _SpecPower) * _SpecIntensity;
                col += mainLight.color * spec;

                // foam: along the shore / around objects, and on the wave crest (vertex colour red = crest foam)
                float n1 = VNoise(posWS.xz * 1.8 + float2(t * 0.3, -t * 0.2));
                float n2 = VNoise(posWS.xz * 4.5 - float2(t * 0.4, t * 0.1));
                float foamNoise = n1 * 0.6 + n2 * 0.4;
                float shore = saturate(1.0 - depthDiff / max(0.001, _FoamDistance));
                shore = smoothstep(0.15, 0.95, shore * (0.55 + foamNoise));
                float crest = smoothstep(0.25, 0.75, IN.color.r * (0.55 + foamNoise));
                float foam = saturate(shore + crest);
                col = lerp(col, _FoamColor.rgb, foam * 0.9);

                float alpha = IN.color.a * lerp(_ShallowColor.a, 1.0, depthT);
                alpha = max(alpha, foam * IN.color.a);
                alpha = saturate(alpha + fres * 0.3 * IN.color.a);
                return half4(col, alpha);
            }
            ENDHLSL
        }
    }
}

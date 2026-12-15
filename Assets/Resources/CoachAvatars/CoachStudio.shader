Shader "MetaSpine/CoachStudio"
{
    Properties
    {
        _MainTex ("Base color", 2D) = "white" {}
        _Color ("Base color factor", Color) = (1,1,1,1)
        _BumpMap ("Normal", 2D) = "bump" {}
        _BumpScale ("Normal scale", Float) = 1
        _MetallicGlossMap ("Metallic and smoothness", 2D) = "white" {}
        _Metallic ("Metallic", Range(0,1)) = 0
        _Glossiness ("Smoothness", Range(0,1)) = 0.5
        _GlossMapScale ("Map smoothness", Float) = 1
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" }
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_local __ _NORMALMAP
            #pragma multi_compile_local __ _METALLICGLOSSMAP
            #include "UnityCG.cginc"
            sampler2D _MainTex, _BumpMap, _MetallicGlossMap;
            float4 _MainTex_ST;
            half4 _Color;
            half _Metallic, _Glossiness, _GlossMapScale, _BumpScale;

            struct Varyings
            {
                float4 position : SV_POSITION;
                float2 uv : TEXCOORD0;
                half3 normal : TEXCOORD1;
                #if defined(_NORMALMAP)
                half3 tangent : TEXCOORD2;
                half3 bitangent : TEXCOORD3;
                #endif
            };

            Varyings vert(appdata_full v)
            {
                Varyings o;
                o.position = UnityObjectToClipPos(v.vertex);
                o.uv = TRANSFORM_TEX(v.texcoord, _MainTex);
                o.normal = normalize(mul((float3x3)UNITY_MATRIX_IT_MV, v.normal));
                #if defined(_NORMALMAP)
                float3 worldTangent = UnityObjectToWorldDir(v.tangent.xyz);
                float3 worldBitangent = cross(UnityObjectToWorldNormal(v.normal), worldTangent)
                    * v.tangent.w * unity_WorldTransformParams.w;
                o.tangent = mul((float3x3)UNITY_MATRIX_V, worldTangent);
                o.bitangent = mul((float3x3)UNITY_MATRIX_V, worldBitangent);
                #endif
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                half3 n = normalize(i.normal);
                #if defined(_NORMALMAP)
                // Embedded VRM normals arrive as linear RGB, including on ASTC targets.
                half3 detail = tex2D(_BumpMap, i.uv).rgb * 2.0h - 1.0h;
                detail.xy *= _BumpScale;
                n = normalize(n * detail.z + i.tangent * detail.x + i.bitangent * detail.y);
                #endif
                half3 base = tex2D(_MainTex, i.uv).rgb * _Color.rgb;
                half metallic = _Metallic, smoothness = _Glossiness;
                #if defined(_METALLICGLOSSMAP)
                half4 mask = tex2D(_MetallicGlossMap, i.uv);
                metallic = mask.r;
                smoothness = mask.a * _GlossMapScale;
                #endif
                // Softbox above and to camera left, with broad neutral fill.
                half3 key = half3(-0.44, 0.55, 0.71);
                half diffuse = saturate(0.5h + 0.5h * dot(n, key));
                half exposure = 0.60h + 1.85h * diffuse * diffuse;
                half3 color = base * exposure / (1.0h + base * max(0.0h, exposure - 1.0h));
                half reflection = pow(saturate(dot(n, normalize(key + half3(0,0,1)))), lerp(8.0h, 64.0h, smoothness));
                color += lerp(half3(0.032h,0.032h,0.032h), base, metallic) * reflection * (0.35h + smoothness);
                return half4(color, 1);
            }
            ENDCG
        }
    }
}

Shader "RingExercise/RingSweep"
{
    Properties
    {
        [PerRendererData] _MainTex ("Sprite", 2D) = "white" {}
        [PerRendererData] _Sweep ("Swept half-plane", Vector) = (0,0,0,0)
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "CanUseSpriteAtlas"="False" }
        Cull Off ZWrite Off Lighting Off
        Blend One OneMinusSrcAlpha
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            sampler2D _MainTex;
            float4 _Sweep;
            struct Vertex {float4 pos:POSITION;float2 uv:TEXCOORD0;fixed4 color:COLOR;};
            struct Pixel {float4 pos:SV_POSITION;float2 uv:TEXCOORD0;fixed4 color:COLOR;};
            Pixel vert(Vertex v)
            {
                Pixel o;
                o.pos = UnityObjectToClipPos(v.pos);
                o.uv = v.uv;
                o.color = v.color;
                return o;
            }
            fixed4 frag(Pixel p):SV_Target
            {
                clip(dot(p.uv - 0.5, _Sweep.xy));
                fixed4 c = tex2D(_MainTex, p.uv);
                #ifndef UNITY_COLORSPACE_GAMMA
                c.rgb = LinearToGammaSpace(c.rgb);
                #endif
                c *= p.color;
                c.rgb *= c.a;
                return c;
            }
            ENDCG
        }
    }
}

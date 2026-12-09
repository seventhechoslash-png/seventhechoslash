// ============================================================
//  SpriteHitFlash.shader  –  Seventh Echo
//
//  Paints a sprite as a solid silhouette of _FlashColor, keeping
//  only the sprite's alpha (its outline). Used by EnemyHitFlash on
//  an overlay renderer that sits on top of the enemy sprite.
//
//  Unlit on purpose: the flash must read bright even in dark areas
//  of the level, regardless of 2D lights.
//
//  MUST live inside a folder named "Resources" so it is included in
//  builds (EnemyHitFlash finds it with Shader.Find).
//    Assets/Resources/Shaders/SpriteHitFlash.shader
// ============================================================
Shader "SeventhEcho/Sprite Hit Flash"
{
    Properties
    {
        [PerRendererData] _MainTex ("Sprite Texture", 2D) = "white" {}
        [HDR] _FlashColor ("Flash Color", Color) = (1, 1, 1, 1)
    }

    SubShader
    {
        Tags
        {
            "Queue"             = "Transparent"
            "RenderType"        = "Transparent"
            "RenderPipeline"    = "UniversalPipeline"
            "IgnoreProjector"   = "True"
            "PreviewType"       = "Plane"
            "CanUseSpriteAtlas" = "True"
        }

        Blend SrcAlpha OneMinusSrcAlpha
        Cull Off
        ZWrite Off

        Pass
        {
            // The URP 2D Renderer draws this pass for sprites.
            Tags { "LightMode" = "Universal2D" }

            HLSLPROGRAM
            #pragma vertex   vert
            #pragma fragment frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float4 color      : COLOR;
                float2 uv         : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                half4  color      : COLOR;
                float2 uv         : TEXCOORD0;
            };

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);

            CBUFFER_START(UnityPerMaterial)
                half4 _FlashColor;
            CBUFFER_END

            Varyings vert (Attributes v)
            {
                Varyings o;
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                o.uv         = v.uv;
                o.color      = v.color;   // SpriteRenderer.color (alpha drives the fade)
                return o;
            }

            half4 frag (Varyings i) : SV_Target
            {
                half texAlpha = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, i.uv).a;
                half alpha    = texAlpha * i.color.a * _FlashColor.a;
                return half4(_FlashColor.rgb * i.color.rgb, alpha);
            }
            ENDHLSL
        }
    }

    Fallback Off
}

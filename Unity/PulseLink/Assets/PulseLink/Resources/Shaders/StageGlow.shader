Shader "PulseLink/StageGlow"
{
    Properties
    {
        _Color ("Tint", Color) = (1, 1, 1, 1)
        _Emission ("Emission Intensity", Float) = 1
        _FogColor ("Fog Color", Color) = (0.015, 0.035, 0.10, 1)
        _FogDensity ("Fog Density", Float) = 0.025
        _Softness ("UV Edge Softness", Range(0, 0.5)) = 0
    }

    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent" "IgnoreProjector" = "True" }
        LOD 100
        Blend SrcAlpha One
        ZWrite Off
        Cull Off

        Pass
        {
            Tags { "LightMode" = "Always" }

            CGPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 2.0
            #include "UnityCG.cginc"

            float4 _Color;
            float _Emission;
            float4 _FogColor;
            float _FogDensity;
            float _Softness;

            struct Attributes
            {
                float4 position : POSITION;
                float2 uv : TEXCOORD0;
                float4 color : COLOR;
            };

            struct Varyings
            {
                float4 position : SV_POSITION;
                float3 worldPosition : TEXCOORD0;
                float2 uv : TEXCOORD1;
                float4 color : COLOR;
            };

            Varyings Vert (Attributes input)
            {
                Varyings output;
                output.position = UnityObjectToClipPos(input.position);
                output.worldPosition = mul(unity_ObjectToWorld, input.position).xyz;
                output.uv = input.uv;
                output.color = input.color * _Color;
                return output;
            }

            half4 Frag (Varyings input) : SV_Target
            {
                float edgeFade = 1.0;
                // Zero is deliberately UV-independent for arbitrary stage meshes.
                if (_Softness > 0.0001)
                {
                    float2 edgeDistance = min(input.uv, 1.0 - input.uv);
                    edgeFade = smoothstep(0.0, min(_Softness, 0.5), min(edgeDistance.x, edgeDistance.y));
                }

                float distanceToCamera = distance(input.worldPosition, _WorldSpaceCameraPos);
                float fogDistance = max(0.0, _FogDensity) * distanceToCamera;
                float transmission = exp2(-fogDistance * fogDistance * 1.442695);
                float3 color = input.color.rgb * max(0.0, _Emission);
                // Additive light fades through alpha once. Applying the same fog to RGB
                // would square the attenuation and hide distant rails and stars.
                float alpha = saturate(input.color.a) * edgeFade * transmission;
                return half4(color, alpha);
            }
            ENDCG
        }
    }
    Fallback Off
}

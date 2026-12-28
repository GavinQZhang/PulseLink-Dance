Shader "PulseLink/StageSurface"
{
    Properties
    {
        _Color ("Tint", Color) = (1, 1, 1, 1)
        _Emission ("Emission Intensity", Float) = 1
        _FogColor ("Fog Color", Color) = (0.015, 0.035, 0.10, 1)
        _FogDensity ("Fog Density", Float) = 0.025
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry" }
        LOD 100
        ZWrite On
        Cull Back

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

            struct Attributes
            {
                float4 position : POSITION;
                float3 normal : NORMAL;
                float4 color : COLOR;
            };

            struct Varyings
            {
                float4 position : SV_POSITION;
                float3 worldPosition : TEXCOORD0;
                float3 worldNormal : TEXCOORD1;
                float4 color : COLOR;
            };

            Varyings Vert (Attributes input)
            {
                Varyings output;
                output.position = UnityObjectToClipPos(input.position);
                output.worldPosition = mul(unity_ObjectToWorld, input.position).xyz;
                output.worldNormal = UnityObjectToWorldNormal(input.normal);
                output.color = input.color * _Color;
                return output;
            }

            half4 Frag (Varyings input) : SV_Target
            {
                float3 normal = normalize(input.worldNormal);
                // World +Y is the top; world -Z faces the stage audience.
                float top = saturate(normal.y);
                float front = saturate(-normal.z);
                float faceBrightness = 0.52 + 0.48 * top + 0.24 * front;
                float3 color = input.color.rgb * faceBrightness * max(0.0, _Emission);

                float distanceToCamera = distance(input.worldPosition, _WorldSpaceCameraPos);
                float fogDistance = max(0.0, _FogDensity) * distanceToCamera;
                float transmission = exp2(-fogDistance * fogDistance * 1.442695);
                color = lerp(_FogColor.rgb, color, transmission);
                return half4(color, 1.0);
            }
            ENDCG
        }
    }
    Fallback Off
}

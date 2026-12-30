Shader "GpuTest/ProceduralVertices"
{
    Properties
    {
        _Scale ("Scale", Float) = 2
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }

        Pass
        {
            Name "Forward"
            Tags { "LightMode" = "UniversalForward" }

            Cull Off
            ZWrite On
            ZTest LEqual

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Vertex
            {
                float3 localPos;
                float3 normal;
            };

            StructuredBuffer<Vertex> _Vertices;

            CBUFFER_START(UnityPerMaterial)
                float _Scale;
            CBUFFER_END

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 normalWS   : TEXCOORD0;
                float3 localPos   : TEXCOORD1;
            };

            Varyings vert(uint vertexID : SV_VertexID)
            {
                Vertex v = _Vertices[vertexID];

                Varyings o;
                o.positionCS = TransformWorldToHClip(v.localPos * _Scale);
                o.normalWS   = v.normal;
                o.localPos   = v.localPos;
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                float3 n = normalize(i.normalWS);
                float ndl = saturate(dot(n, normalize(float3(0.4, 0.8, 0.35)))) * 0.75 + 0.25;

                float t = saturate(i.localPos.y * _Scale * 0.5 + 0.5);
                float3 color = lerp(float3(0.05, 0.2, 0.55), float3(0.25, 0.85, 0.6), t);

                return half4(color * ndl, 1.0);
            }
            ENDHLSL
        }
    }
}

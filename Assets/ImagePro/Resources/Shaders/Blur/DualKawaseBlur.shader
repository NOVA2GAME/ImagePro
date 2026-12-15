Shader "Hidden/IMGPro/DualKawaseBlur"
{
    SubShader
    {
        Cull Off
        ZWrite Off
        ZTest Always
        Blend Off
        
        HLSLINCLUDE

        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        CBUFFER_START(UnityPerMaterial)
        float4 _MainTex_TexelSize;
        half _Radius;
        CBUFFER_END
        
        TEXTURE2D_X(_MainTex);
        SAMPLER(sampler_LinearClamp);
        
        struct VertexInput
        {
            uint vertexID: SV_VertexID;
            UNITY_VERTEX_INPUT_INSTANCE_ID
        };

        struct VertexOutputDownsample
        {
            float4 position: SV_POSITION;
            float4 texcoord: TEXCOORD0;
            float4 texcoord1: TEXCOORD1;
            float4 texcoord2: TEXCOORD2;
            UNITY_VERTEX_OUTPUT_STEREO
        };

        struct VertexOutputUpsample
        {
            float4 position: SV_POSITION;
            float4 texcoord1: TEXCOORD1;
            float4 texcoord2: TEXCOORD2;
            float4 texcoord3: TEXCOORD3;
            float4 texcoord4: TEXCOORD4;
            UNITY_VERTEX_OUTPUT_STEREO
        };

        void GetFullScreenVertexData(VertexInput vs_in, out float4 posCS, out float2 screenUV)
        {
            posCS = GetFullScreenTriangleVertexPosition(vs_in.vertexID);
            screenUV = GetFullScreenTriangleTexCoord(vs_in.vertexID);
        }

        float4 GetGatherCoords(float2 uv, float4 texelSize)
        {
            half4 offset = half2(-0.5h, 0.5h).xxyy;
            offset *= texelSize.xyxy;
            return uv.xyxy + offset;
        }

        VertexOutputDownsample vertDown(VertexInput vs_in)
        {
            VertexOutputDownsample vs_out;

            UNITY_SETUP_INSTANCE_ID(vs_in);
            UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(vs_out);

            float4 posCS;
            float2 screenUV;
            GetFullScreenVertexData(vs_in, posCS, screenUV);

            vs_out.position = float4(posCS.xy, 0.0, 1.0);
            vs_out.texcoord = GetGatherCoords(screenUV, _MainTex_TexelSize);

            float2 halfPixel = _MainTex_TexelSize.xy * 0.5;
            float2 offset = float2(_Radius, _Radius);

            vs_out.texcoord1.xy = screenUV - halfPixel * offset;
            vs_out.texcoord1.zw = screenUV + halfPixel * offset;

            vs_out.texcoord2.xy = screenUV - float2(halfPixel.x, -halfPixel.y) * offset;
            vs_out.texcoord2.zw = screenUV + float2(halfPixel.x, -halfPixel.y) * offset;
            
            return vs_out;
        }

        inline float DitherNoise(uint2 n)
        {
            static const float g = 1.32471795724474602596;
            static const float a1 = 1.0/g;
            static const float a2 = 1.0 / (g * g);
            return frac(a1 * n.x + a2 * n.y) * 2.0 - 1.0;
        }

        half4 fragDown(VertexOutputDownsample fs_in): SV_Target
        {
            UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(fs_in);
            half4 output = SAMPLE_TEXTURE2D_X(_MainTex, sampler_LinearClamp, UnityStereoTransformScreenSpaceTex(fs_in.texcoord.xy)) * 4.0;
            output += SAMPLE_TEXTURE2D_X(_MainTex, sampler_LinearClamp, UnityStereoTransformScreenSpaceTex(fs_in.texcoord1.xy));
            output += SAMPLE_TEXTURE2D_X(_MainTex, sampler_LinearClamp, UnityStereoTransformScreenSpaceTex(fs_in.texcoord1.zw));
            output += SAMPLE_TEXTURE2D_X(_MainTex, sampler_LinearClamp, UnityStereoTransformScreenSpaceTex(fs_in.texcoord2.xy));
            output += SAMPLE_TEXTURE2D_X(_MainTex, sampler_LinearClamp, UnityStereoTransformScreenSpaceTex(fs_in.texcoord2.zw));
            output *= 0.125;
            
            return output;
        }

        VertexOutputUpsample vertUp(VertexInput vs_in)
        {
            VertexOutputUpsample vs_out;

            UNITY_SETUP_INSTANCE_ID(vs_in);
            UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(vs_out);

            float4 posCS;
            float2 screenUV;
            GetFullScreenVertexData(vs_in, posCS, screenUV);

            vs_out.position = float4(posCS.xy, 0.0, 1.0);

            float2 halfPixel = _MainTex_TexelSize.xy * 0.5;
            float2 offset = float2(_Radius, _Radius);

            vs_out.texcoord1.xy = screenUV + float2(-halfPixel.x * 2.0, 0.0) * offset;
            vs_out.texcoord1.zw = screenUV + float2(-halfPixel.x, halfPixel.y) * offset;

            vs_out.texcoord2.xy = screenUV + float2(0.0, halfPixel.y * 2.0) * offset;
            vs_out.texcoord2.zw = screenUV + halfPixel * offset;

            vs_out.texcoord3.xy = screenUV + float2(halfPixel.x * 2.0, 0.0) * offset;
            vs_out.texcoord3.zw = screenUV + float2(halfPixel.x, -halfPixel.y) * offset;

            vs_out.texcoord4.xy = screenUV + float2(0.0, -halfPixel.y * 2.0) * offset;
            vs_out.texcoord4.zw = screenUV - halfPixel * offset;
            
            return vs_out;
        }

        half4 fragUp(VertexOutputUpsample fs_in): SV_Target
        {
            UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(fs_in);
            half4 output = SAMPLE_TEXTURE2D_X(_MainTex, sampler_LinearClamp, UnityStereoTransformScreenSpaceTex(fs_in.texcoord1.xy));
            output += SAMPLE_TEXTURE2D_X(_MainTex, sampler_LinearClamp, UnityStereoTransformScreenSpaceTex(fs_in.texcoord1.zw)) * 2.0;
            output += SAMPLE_TEXTURE2D_X(_MainTex, sampler_LinearClamp, UnityStereoTransformScreenSpaceTex(fs_in.texcoord2.xy));
            output += SAMPLE_TEXTURE2D_X(_MainTex, sampler_LinearClamp, UnityStereoTransformScreenSpaceTex(fs_in.texcoord2.zw)) * 2.0;
            output += SAMPLE_TEXTURE2D_X(_MainTex, sampler_LinearClamp, UnityStereoTransformScreenSpaceTex(fs_in.texcoord3.xy));
            output += SAMPLE_TEXTURE2D_X(_MainTex, sampler_LinearClamp, UnityStereoTransformScreenSpaceTex(fs_in.texcoord3.zw)) * 2.0;
            output += SAMPLE_TEXTURE2D_X(_MainTex, sampler_LinearClamp, UnityStereoTransformScreenSpaceTex(fs_in.texcoord4.xy));
            output += SAMPLE_TEXTURE2D_X(_MainTex, sampler_LinearClamp, UnityStereoTransformScreenSpaceTex(fs_in.texcoord4.zw)) * 2.0;
            // 四个轴向样本权重为 1，四个对角样本权重为 2，归一化后纯色不随层数变暗。
            return output * (1.0 / 12.0);
        }

        half4 fragFinal(VertexOutputUpsample fs_in): SV_Target
        {
            half4 output = fragUp(fs_in);
            // 按输出像素生成固定的零均值噪声。接近黑色时对称缩小振幅，避免负值被截断后偏亮。
            float3 amplitude = clamp(output.rgb, 0.0, 0.5 / 255.0);
            output.rgb += DitherNoise((uint2)fs_in.position.xy) * amplitude;
            return output;
        }
        
        ENDHLSL
        
        Pass
        {
            HLSLPROGRAM

            #pragma target 3.0
            #pragma prefer_hlslcc gles
            #pragma exclude_renderers d3d11_9x

            #pragma vertex vertDown
            #pragma fragment fragDown
            
            
            ENDHLSL
        }

        Pass
        {
            HLSLPROGRAM

            #pragma target 3.0
            #pragma prefer_hlslcc gles
            #pragma exclude_renderers d3d11_9x

            #pragma vertex vertUp
            #pragma fragment fragUp
            
            ENDHLSL
        }

        Pass
        {
            HLSLPROGRAM
            #pragma target 3.0
            #pragma prefer_hlslcc gles
            #pragma exclude_renderers d3d11_9x
            #pragma vertex vertUp
            #pragma fragment fragFinal
            ENDHLSL
        }
    }
    Fallback Off
}

Shader "Hidden/IMGPro/CameraLayerComposition"
{
    Properties
    {
        _MainTex ("Source", 2D) = "white" {}
    }
    SubShader
    {
        Cull Off
        ZWrite Off
        ZTest Always
        Blend Off
        HLSLINCLUDE
        #include "UnityCG.cginc"
        sampler2D _MainTex;
        sampler2D _CameraLayerCoverage;
        sampler2D _CameraLayerBackground;
        half _CameraLayerHasBackground;
        float4 _CameraLayerViewport;

        half4 RestoreAlpha(v2f_img input) : SV_Target
        {
            half4 color = tex2D(_MainTex, input.uv);
            color.a = tex2D(_CameraLayerCoverage, input.uv).a;
            return color;
        }

        half4 Compose(v2f_img input) : SV_Target
        {
            half4 color = tex2D(_MainTex, input.uv);
            half alpha = saturate(tex2D(_CameraLayerCoverage, input.uv).a);
            float2 backgroundUV = _CameraLayerViewport.xy + input.uv * _CameraLayerViewport.zw;
            half4 background = tex2D(_CameraLayerBackground, backgroundUV) * _CameraLayerHasBackground;
            return half4(color.rgb + background.rgb * (1 - alpha), alpha + background.a * (1 - alpha));
        }

        half4 BlurBackground(v2f_img input) : SV_Target
        {
            half4 layer = tex2D(_MainTex, input.uv);
            float2 backgroundUV = _CameraLayerViewport.xy + input.uv * _CameraLayerViewport.zw;
            half4 background = tex2D(_CameraLayerBackground, backgroundUV);
            return half4(layer.rgb + background.rgb * (1 - saturate(layer.a)), 1);
        }

        half4 PublishViewport(v2f_img input) : SV_Target
        {
            float2 localUV = (input.uv - _CameraLayerViewport.xy) / _CameraLayerViewport.zw;
            clip(min(min(localUV.x, 1 - localUV.x), min(localUV.y, 1 - localUV.y)));
            return tex2D(_MainTex, localUV);
        }
        ENDHLSL

        Pass
        {
            HLSLPROGRAM
            #pragma vertex vert_img
            #pragma fragment RestoreAlpha
            ENDHLSL
        }
        Pass
        {
            HLSLPROGRAM
            #pragma vertex vert_img
            #pragma fragment Compose
            ENDHLSL
        }
        Pass
        {
            HLSLPROGRAM
            #pragma vertex vert_img
            #pragma fragment BlurBackground
            ENDHLSL
        }
        Pass
        {
            HLSLPROGRAM
            #pragma vertex vert_img
            #pragma fragment PublishViewport
            ENDHLSL
        }
    }
}

Shader "Hidden/SaveToolManager/Menu Blur"
{
    Properties { _MainTex ("Scene", 2D) = "white" {} }
    SubShader
    {
        Cull Off ZWrite Off ZTest Always
        CGINCLUDE
        #include "UnityCG.cginc"
        sampler2D _MainTex;
        float2 _Stride;
        half4 soften(v2f_img i) : SV_Target
        {
            float2 d = 1.7 / float2(1600,900);
            return .25*(tex2D(_MainTex,i.uv+d)+tex2D(_MainTex,i.uv-d)+
                        tex2D(_MainTex,i.uv+float2(d.x,-d.y))+tex2D(_MainTex,i.uv+float2(-d.x,d.y)));
        }
        half4 gaussian(v2f_img i) : SV_Target
        {
            // Symmetric normal kernel, truncated at three standard deviations.
            half4 c = tex2D(_MainTex,i.uv)*.199676;
            const half weights[6]={.176213,.121109,.064825,.027023,.008774,.002218};
            [unroll] for(int k=0;k<6;k++){
                float2 d=(k+1)*.5*_Stride;
                c += weights[k]*(tex2D(_MainTex,i.uv+d)+tex2D(_MainTex,i.uv-d));
            }
            return c;
        }
        ENDCG
        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment soften
            ENDCG
        }
        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment gaussian
            ENDCG
        }
    }
    Fallback Off
}

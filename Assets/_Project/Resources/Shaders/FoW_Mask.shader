Shader "Custom/FoW_Mask"
{
    // Draws nothing. It is the material on a vision mesh that has no other: the mesh exists to be
    // stamped into the fog textures by FogOfWarManager, not to be seen by the main camera.
    // (It used to write a stencil bit for Custom/FoW_Shadow, a URP-only shader that is gone.)
    Properties { }
    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Transparent-1" }
        Pass
        {
            ColorMask 0
            ZWrite Off
            ZTest Always

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            float4 vert(float4 vertex : POSITION) : SV_POSITION
            {
                return UnityObjectToClipPos(vertex);
            }

            fixed4 frag() : SV_Target { return fixed4(0, 0, 0, 0); }
            ENDCG
        }
    }
}

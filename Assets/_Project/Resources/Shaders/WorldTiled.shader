// Tiles a texture in world space, so every wall and floor shares one material no matter how the
// mesh is scaled (walls are unit cubes stretched to length; their own UVs would smear).
// Up-facing surfaces use _MainTex on world XZ; side faces use _SideTex on world XY / ZY.
// Built-in pipeline surface shader. Lives in Resources so it is included in player builds.
Shader "HunterVsHider/WorldTiled"
{
    Properties
    {
        _Color ("Tint", Color) = (1,1,1,1)
        _MainTex ("Top (world XZ)", 2D) = "white" {}
        _SideTex ("Sides (world XY / ZY)", 2D) = "white" {}
        _TileSize ("Metres per texture repeat", Float) = 2
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" }
        LOD 200

        CGPROGRAM
        #pragma surface surf Standard fullforwardshadows
        #pragma target 3.0

        sampler2D _MainTex;
        sampler2D _SideTex;
        fixed4 _Color;
        float _TileSize;

        struct Input
        {
            float3 worldPos;
            float3 worldNormal;
        };

        void surf(Input IN, inout SurfaceOutputStandard o)
        {
            float3 n = abs(IN.worldNormal);
            float inv = 1.0 / max(_TileSize, 0.01);

            fixed4 top = tex2D(_MainTex, IN.worldPos.xz * inv);
            fixed4 sideX = tex2D(_SideTex, IN.worldPos.zy * inv);
            fixed4 sideZ = tex2D(_SideTex, IN.worldPos.xy * inv);

            fixed4 c = n.y > 0.5 ? top : (n.x > n.z ? sideX : sideZ);
            o.Albedo = c.rgb * _Color.rgb;
            o.Metallic = 0;
            o.Smoothness = 0;
            o.Alpha = 1;
        }
        ENDCG
    }
    FallBack "Diffuse"
}

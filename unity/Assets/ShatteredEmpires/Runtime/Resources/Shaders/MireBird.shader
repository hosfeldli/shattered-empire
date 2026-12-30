// fb/tidemass (2026-12-29): the Swarm's birds (MireFlock.compute / MireFlock.cs). One procedural draw of 15 vertices
// (body, two wings, tail: five triangles) per bird, straight from _Birds: oriented along its flight, its wings beating
// by its own phase (a glide when it dives), banking into its turns. Raven-dark chitin-feathers with a faint cold
// sheen (the Swarm's cyan, so it never reads as one of your aircraft); past a few pixels the bird is held at ~3 px, so
// the swarm reads as a dark swirling cloud from the far zoom. Casts shadows: a speckle on the ground below it.
Shader "SE/MireBird"
{
    Properties
    {
        _Sheen ("Sheen", Color) = (.15, 1, .9, 1)
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }
        Cull Off
        HLSLINCLUDE
        #include "SECommon.hlsl"
        struct Bird { float4 p; float4 v; float4 info; };
        StructuredBuffer<Bird> _Birds;
        float4 _Sheen;
        float _FlockPix;     // pixels per world unit at distance 1 (0: no floor)
        float _FlockSpan;    // wingspan, world units

        // the 15 corners: x right, y up, z forward (span 1); w 1 on a wing tip / wing trailing corner (beats)
        static const float4 Corners[15] =
        {
            // body (a slim diamond, two triangles)
            float4(0, 0, .30, 0), float4(.05, 0, 0, 0), float4(0, .02, -.18, 0),
            float4(0, 0, .30, 0), float4(0, .02, -.18, 0), float4(-.05, 0, 0, 0),
            // wings
            float4(.04, 0, .10, 0), float4(.50, 0, -.04, 1), float4(.04, 0, -.10, 0),
            float4(-.04, 0, .10, 0), float4(-.04, 0, -.10, 0), float4(-.50, 0, -.04, 1),
            // the tail fan
            float4(0, .01, -.14, 0), float4(.08, 0, -.30, 0), float4(-.08, 0, -.30, 0),
        };

        void BirdVertex(uint iid, uint vid, out float3 pw, out float3 nw, out float alive)
        {
            Bird b = _Birds[iid];
            alive = b.v.w == 0 ? 1 : 0;
            if (b.v.w < 0) { pw = 0; nw = float3(0, 1, 0); alive = -1; return; }
            float4 c = Corners[vid];
            float3 v = b.v.xyz; float sp = length(v);
            float3 fw = sp > 1e-3 ? v / sp : float3(0, 0, 1);
            if (b.v.w != 0) fw = normalize(float3(sin(b.p.w), -.6, cos(b.p.w * 1.3)));        // tumbling down
            float3 rt = normalize(cross(float3(0, 1, 0), fw) + float3(1e-4, 0, 0));
            float3 up = cross(fw, rt);
            float flap = b.v.w == 0 ? sin(b.p.w) * .9 : sin(b.p.w * 3.0) * .3;
            float glide = saturate(-v.y * 2.5);
            flap *= 1 - glide * .85;
            // the wing beat: the tip swings up and down round the body's axis
            float side = sign(c.x);
            float lift = c.w * flap * .36;   // ~35 degrees at the tip
            float3 lp = float3(c.x * (1 - abs(flap) * .12 * c.w), c.y + lift, c.z);
            float dist = max(distance(b.p.xyz, _WorldSpaceCameraPos), .01);
            float span = _FlockSpan;
            if (_FlockPix > 0) span = max(span, 4.0 * dist / _FlockPix);
            pw = b.p.xyz + (rt * lp.x + up * lp.y + fw * lp.z) * span;
            nw = normalize(up + rt * side * flap * c.w * .8);
        }
        ENDHLSL

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile_fog
            struct Varyings { float4 positionCS : SV_POSITION; float3 positionWS : TEXCOORD0; half3 normalWS : TEXCOORD1; float fogCoord : TEXCOORD2; half alive : TEXCOORD3; };
            Varyings vert(uint vid : SV_VertexID, uint iid : SV_InstanceID)
            {
                float3 p, n; float alive;
                BirdVertex(iid, vid, p, n, alive);
                Varyings o;
                o.positionWS = p; o.normalWS = n; o.alive = (half)alive;
                o.positionCS = alive < 0 ? float4(0, 0, -1, 1) : TransformWorldToHClip(p);
                o.fogCoord = ComputeFogFactor(o.positionCS.z);
                return o;
            }
            half4 frag(Varyings i, bool front : SV_IsFrontFace) : SV_Target
            {
                half3 n = normalize((float3)i.normalWS) * (front ? 1 : -1);
                half3 albedo = half3(.035h, .032h, .036h);
                half3 color = SE_Shade(albedo, i.positionWS, n, 0);
                half3 viewDir = normalize(GetWorldSpaceViewDir(i.positionWS));
                half rim = pow(1.0h - saturate(abs(dot(n, viewDir))), 3.0h);
                color += (half3)_Sheen.rgb * (rim * .06h + .012h) * i.alive;   // a faint cold sheen, not a glow
                return half4(SE_ApplyFog(color, i.positionWS, i.fogCoord), 1);
            }
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }
            ZWrite On ZTest LEqual ColorMask 0
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
            float4 vert(uint vid : SV_VertexID, uint iid : SV_InstanceID) : SV_POSITION
            {
                float3 p, n; float alive;
                BirdVertex(iid, vid, p, n, alive);
                return alive < 0 ? float4(0, 0, -1, 1) : SE_ShadowPositionCS(p, n);
            }
            half4 frag() : SV_Target { return 0; }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On ColorMask R
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag
            float4 vert(uint vid : SV_VertexID, uint iid : SV_InstanceID) : SV_POSITION
            {
                float3 p, n; float alive;
                BirdVertex(iid, vid, p, n, alive);
                return alive < 0 ? float4(0, 0, -1, 1) : TransformWorldToHClip(p);
            }
            half4 frag() : SV_Target { return 0; }
            ENDHLSL
        }
    }
}

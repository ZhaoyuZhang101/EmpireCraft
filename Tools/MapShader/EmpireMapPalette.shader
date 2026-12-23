// 显卡上色(用户 2026-11-28 问"ck3 怎么不卡"，选"照 CK3 改")：
// 地图上每格不再由 CPU 算好颜色写进整图，而是记"属于哪座城"(编号图)，每帧由这里按编号查表上色。表的布局见
// Scripts/GeneralSystems/SmoothBorders.Gpu.cs：
//   编号图 _MainTex：每格 R、G = 城编号(16 位，0 = 不归城)，B、A = 覆盖归属(16 位：0 = 照城的归属，65535 = 水面，
//                    65534 = 不归谁，其余 = 这一格另归的一方，被占、逐格推进、无人区补的归属)
//   城表 _CityTex：城编号 → R、G 归属编号(16 位)，B 兼属斜纹几道
//   斜纹表 _StripeTex：城 c 第 k 道斜纹在第 c×每城道数+k 格
//   颜色表 _OwnerTex(sRGB)：归属编号 o → 第 2o 格内色、2o+1 外框色
//   归属信息表 _InfoTex：第 o 格 R、G 帝国编号，B 交战表位置，A 标记(128 提亮，64 所属帝国是藩国的朝堂)
//   交战表 _WarTex：第 (乙位置) 行第 (甲位置) 列 R = 甲打不打乙
// 规则同 SmoothBorders.ColorZone、Lifted：四邻里有归属不同的格(水面不算，海岸不描边)是边框——边框上挨着交战一方的(打仗时)
// 画战线(编号小的一侧红、暗红每两格相间，对面一侧全暗红，同 BorderLine)，再看挨着帝国外面的(国家图层)描金(藩国的朝堂描赤铜)，其余外框色；里面画内色，兼属的城每两格换一道斜纹(纯净地图)，悬停、选中的提亮。
// 不归谁的格透明
Shader "EmpireCraft/MapPalette"
{
    Properties
    {
        [PerRendererData] _MainTex ("Id map", 2D) = "black" {}
        _CityTex ("City table", 2D) = "black" {}
        _OwnerTex ("Owner colors", 2D) = "black" {}
        _InfoTex ("Owner info", 2D) = "black" {}
        _WarTex ("War table", 2D) = "black" {}
        _StripeTex ("Stripe table", 2D) = "black" {}
        _MapSize ("Map size", Vector) = (1, 1, 0, 0)
        _CitySize ("City table size", Vector) = (256, 256, 0, 0)
        _OwnerSize ("Owner colors size", Vector) = (256, 32, 0, 0)
        _InfoSize ("Owner info size", Vector) = (256, 16, 0, 0)
        _StripeSize ("Stripe table size, stripes per city", Vector) = (256, 64, 8, 0)
        _Flags ("Front, gold, stripes, lift", Vector) = (0, 0, 0, 0.32)
    }
    SubShader
    {
        Tags { "Queue" = "Transparent" "IgnoreProjector" = "True" "RenderType" = "Transparent" "PreviewType" = "Plane" "CanUseSpriteAtlas" = "False" }
        Cull Off
        Lighting Off
        ZWrite Off
        Blend One OneMinusSrcAlpha

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            sampler2D _CityTex;
            sampler2D _OwnerTex;
            sampler2D _InfoTex;
            sampler2D _WarTex;
            sampler2D _StripeTex;
            float4 _MapSize;
            float4 _CitySize;
            float4 _OwnerSize;
            float4 _InfoSize;
            float4 _StripeSize;
            float4 _Flags;

            // 交战的战线(同 MapTone.Front、FrontDark)
            static const fixed4 FrontRed = fixed4(214.0 / 255.0, 98.0 / 255.0, 78.0 / 255.0, 1.0);
            static const fixed4 FrontDark = fixed4(110.0 / 255.0, 34.0 / 255.0, 25.0 / 255.0, 1.0);
            // 帝国的国界(同 MapTone.Brass)
            static const fixed4 EmpireGold = fixed4(196.0 / 255.0, 162.0 / 255.0, 92.0 / 255.0, 1.0);

            // 藩国朝堂的国界(同 MapTone.Copper)
            static const fixed4 VassalCopper = fixed4(198.0 / 255.0, 110.0 / 255.0, 58.0 / 255.0, 1.0);

            struct appdata
            {
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;
                float4 color : COLOR;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                fixed4 color : COLOR;
            };

            v2f vert(appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv;
                o.color = v.color;
                return o;
            }

            float Decode16(float lo, float hi)
            {
                return round(lo * 255.0) + round(hi * 255.0) * 256.0;
            }

            float4 Fetch(sampler2D table, float2 size, float index)
            {
                float y = floor(index / size.x);
                float x = index - y * size.x;
                return tex2Dlod(table, float4((float2(x, y) + 0.5) / size, 0, 0));
            }

            float4 IdAt(float2 t)
            {
                return tex2Dlod(_MainTex, float4((t + 0.5) / _MapSize.xy, 0, 0));
            }

            // 这一格归谁：-1 水面，0 不归谁
            float OwnerOf(float4 id)
            {
                float cover = Decode16(id.b, id.a);
                if (cover >= 65535.0) return -1.0;
                if (cover >= 65534.0) return 0.0;
                if (cover > 0.0) return cover;
                float city = Decode16(id.r, id.g);
                if (city <= 0.0) return 0.0;
                float4 entry = Fetch(_CityTex, _CitySize.xy, city);
                return Decode16(entry.r, entry.g);
            }

            float4 InfoOf(float owner)
            {
                return Fetch(_InfoTex, _InfoSize.xy, owner);
            }

            // 邻格(在图里)：甲打不打它(同 ColorZone 的 Hostile：水面、不归谁、同一方都不算)
            bool Hostile(float slot, float other)
            {
                if (other <= 0.0) return false;
                float otherSlot = round(InfoOf(other).b * 255.0);
                if (otherSlot <= 0.0) return false;
                return Fetch(_WarTex, float2(256, 256), otherSlot * 256.0 + slot).r > 0.5;
            }

            // 邻格(在图里)不属于这个帝国(同 GoldAgainst：不归谁、水面也算外面)
            bool GoldAgainst(float empire, float other)
            {
                if (other <= 0.0) return true;
                float4 info = InfoOf(other);
                return Decode16(info.r, info.g) != empire;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float2 t = clamp(floor(i.uv * _MapSize.xy), float2(0, 0), _MapSize.xy - 1.0);
                float4 id = IdAt(t);
                float owner = OwnerOf(id);
                if (owner <= 0.0) return fixed4(0, 0, 0, 0);
                // 四邻：右、左、上、下；出了图的记 -2(不比)
                float n0 = t.x + 1.0 < _MapSize.x ? OwnerOf(IdAt(t + float2(1, 0))) : -2.0;
                float n1 = t.x > 0.0 ? OwnerOf(IdAt(t - float2(1, 0))) : -2.0;
                float n2 = t.y + 1.0 < _MapSize.y ? OwnerOf(IdAt(t + float2(0, 1))) : -2.0;
                float n3 = t.y > 0.0 ? OwnerOf(IdAt(t - float2(0, 1))) : -2.0;
                bool edge = n0 >= 0.0 && n0 != owner || n1 >= 0.0 && n1 != owner || n2 >= 0.0 && n2 != owner || n3 >= 0.0 && n3 != owner;
                float4 info = InfoOf(owner);
                float marks = round(info.a * 255.0);
                bool lit = marks >= 128.0;
                bool vassal = fmod(marks, 128.0) >= 64.0;
                fixed4 color;
                if (edge)
                {
                    float slot = round(info.b * 255.0);
                    float empire = Decode16(info.r, info.g);
                    bool wars = _Flags.x > 0.5 && slot > 0.0;
                    bool h0 = wars && n0 != owner && Hostile(slot, n0), h1 = wars && n1 != owner && Hostile(slot, n1);
                    bool h2 = wars && n2 != owner && Hostile(slot, n2), h3 = wars && n3 != owner && Hostile(slot, n3);
                    bool front = h0 || h1 || h2 || h3;
                    bool lead = h0 && owner < n0 || h1 && owner < n1 || h2 && owner < n2 || h3 && owner < n3;
                    bool dash = lead && fmod(floor((t.x + t.y) / 2.0), 2.0) < 0.5;
                    bool gold = !front && _Flags.y > 0.5 && empire > 0.0 &&
                                (n0 > -2.0 && GoldAgainst(empire, n0) || n1 > -2.0 && GoldAgainst(empire, n1) ||
                                 n2 > -2.0 && GoldAgainst(empire, n2) || n3 > -2.0 && GoldAgainst(empire, n3));
                    color = front ? (dash ? FrontRed : FrontDark) : gold ? (vassal ? VassalCopper : EmpireGold) : Fetch(_OwnerTex, _OwnerSize.xy, owner * 2.0 + 1.0);
                }
                else
                {
                    color = Fetch(_OwnerTex, _OwnerSize.xy, owner * 2.0);
                    // 兼属斜纹：照城的归属的格(没被覆盖)、这座城有斜纹，每两格换一道(同 ColorZone)
                    float cover = Decode16(id.b, id.a);
                    float city = Decode16(id.r, id.g);
                    if (_Flags.z > 0.5 && cover <= 0.0 && city > 0.0 && color.a > 0.0)
                    {
                        float count = round(Fetch(_CityTex, _CitySize.xy, city).b * 255.0);
                        if (count > 0.0)
                        {
                            float band = fmod(floor((t.x + t.y) / 2.0), count + 1.0);
                            if (band > 0.0)
                                color.rgb = Fetch(_StripeTex, _StripeSize.xy, city * _StripeSize.z + band - 1.0).rgb;
                        }
                    }
                    // 提亮(同 Lifted：只提里面，每个通道向白插值后截断)
                    if (lit && color.a > 0.0)
                    {
                        float3 v = round(color.rgb * 255.0);
                        color.rgb = floor(v + (255.0 - v) * _Flags.w + 0.0001) / 255.0;
                    }
                }
                color.a *= i.color.a;
                color.rgb *= color.a;
                return color;
            }
            ENDCG
        }
    }
}

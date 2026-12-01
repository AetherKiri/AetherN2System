#include <metal_stdlib>
#include <simd/simd.h>

using namespace metal;

struct AlphaMaskPos
{
    float4 _ClipU;
    float4 _ClipV;
};

struct main0_out
{
    float4 OutColor [[color(0)]];
};

struct main0_in
{
    float4 fs_Color [[user(locn0)]];
    float2 fs_TexCoord [[user(locn1)]];
};

fragment main0_out main0(main0_in in [[stage_in]], constant AlphaMaskPos& _40 [[buffer(1)]], texture2d<float> Texture [[texture(0)]], texture2d<float> AlphaMask [[texture(1)]], sampler Sampler [[sampler(0)]], float4 gl_FragCoord [[position]])
{
    main0_out out = {};
    float4 texel = Texture.sample(Sampler, in.fs_TexCoord);
    float3 pixel = float3(gl_FragCoord.xy, 1.0);
    float2 clipUV = float2(dot(_40._ClipU.xyz, pixel), dot(_40._ClipV.xyz, pixel));
    bool _64 = all(clipUV >= float2(0.0));
    bool _71;
    if (_64)
    {
        _71 = all(clipUV <= float2(1.0));
    }
    else
    {
        _71 = _64;
    }
    float _72;
    if (_71)
    {
        _72 = _40._ClipU.w * AlphaMask.sample(Sampler, clipUV).x;
    }
    else
    {
        _72 = 0.0;
    }
    float clipAlpha = _72;
    float alpha = (texel.w * in.fs_Color.w) * clipAlpha;
    out.OutColor = float4(((texel * in.fs_Color) * alpha).xyz, alpha);
    return out;
}

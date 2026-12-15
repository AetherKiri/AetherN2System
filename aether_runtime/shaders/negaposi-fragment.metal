#include <metal_stdlib>
#include <simd/simd.h>

using namespace metal;

struct main0_out
{
    float4 OutColor [[color(0)]];
};

struct main0_in
{
    float2 fs_TexCoord [[user(locn0)]];
};

fragment main0_out main0(main0_in in [[stage_in]], texture2d<float> Input [[texture(0)]], sampler Sampler [[sampler(0)]])
{
    main0_out out = {};
    float4 texel = Input.sample(Sampler, in.fs_TexCoord);
    out.OutColor = float4(float3(1.0) - texel.xyz, texel.w);
    return out;
}

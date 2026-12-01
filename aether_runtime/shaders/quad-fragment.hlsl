cbuffer AlphaMaskPos : register(b1)
{
    float4 _40_ClipU : packoffset(c0);
    float4 _40_ClipV : packoffset(c1);
};

Texture2D<float4> Texture : register(t0);
SamplerState Sampler : register(s0);
Texture2D<float4> AlphaMask : register(t1);

static float4 gl_FragCoord;
static float2 fs_TexCoord;
static float4 fs_Color;
static float4 OutColor;

struct SPIRV_Cross_Input
{
    float4 fs_Color : TEXCOORD0;
    float2 fs_TexCoord : TEXCOORD1;
    float4 gl_FragCoord : SV_Position;
};

struct SPIRV_Cross_Output
{
    float4 OutColor : SV_Target0;
};

void frag_main()
{
    float4 texel = Texture.Sample(Sampler, fs_TexCoord);
    float3 pixel = float3(gl_FragCoord.xy, 1.0f);
    float2 clipUV = float2(dot(_40_ClipU.xyz, pixel), dot(_40_ClipV.xyz, pixel));
    bool _64 = all(bool2(clipUV.x >= 0.0f.xx.x, clipUV.y >= 0.0f.xx.y));
    bool _71;
    if (_64)
    {
        _71 = all(bool2(clipUV.x <= 1.0f.xx.x, clipUV.y <= 1.0f.xx.y));
    }
    else
    {
        _71 = _64;
    }
    float _72;
    if (_71)
    {
        _72 = _40_ClipU.w * AlphaMask.Sample(Sampler, clipUV).x;
    }
    else
    {
        _72 = 0.0f;
    }
    float clipAlpha = _72;
    float alpha = (texel.w * fs_Color.w) * clipAlpha;
    OutColor = float4(((texel * fs_Color) * alpha).xyz, alpha);
}

SPIRV_Cross_Output main(SPIRV_Cross_Input stage_input)
{
    gl_FragCoord = stage_input.gl_FragCoord;
    gl_FragCoord.w = 1.0 / gl_FragCoord.w;
    fs_TexCoord = stage_input.fs_TexCoord;
    fs_Color = stage_input.fs_Color;
    frag_main();
    SPIRV_Cross_Output stage_output;
    stage_output.OutColor = OutColor;
    return stage_output;
}

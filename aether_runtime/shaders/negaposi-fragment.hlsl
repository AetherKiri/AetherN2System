Texture2D<float4> Input : register(t0);
SamplerState Sampler : register(s0);

static float2 fs_TexCoord;
static float4 OutColor;

struct SPIRV_Cross_Input
{
    float2 fs_TexCoord : TEXCOORD0;
};

struct SPIRV_Cross_Output
{
    float4 OutColor : SV_Target0;
};

void frag_main()
{
    float4 texel = Input.Sample(Sampler, fs_TexCoord);
    OutColor = float4(1.0f.xxx - texel.xyz, texel.w);
}

SPIRV_Cross_Output main(SPIRV_Cross_Input stage_input)
{
    fs_TexCoord = stage_input.fs_TexCoord;
    frag_main();
    SPIRV_Cross_Output stage_output;
    stage_output.OutColor = OutColor;
    return stage_output;
}

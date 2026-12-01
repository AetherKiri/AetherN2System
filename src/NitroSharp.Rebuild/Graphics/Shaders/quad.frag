#version 450

#extension GL_EXT_samplerless_texture_functions : enable

layout(set = 1, binding = 0) uniform texture2D Texture;
layout(set = 1, binding = 1) uniform texture2D AlphaMask;
layout(set = 1, binding = 2) uniform sampler Sampler;
layout(set = 1, binding = 3) uniform AlphaMaskPos
{
    vec4 _ClipU;
    vec4 _ClipV;
};

layout(location = 0) in vec4 fs_Color;
layout(location = 1) in vec2 fs_TexCoord;

layout(location = 0) out vec4 OutColor;

void main()
{
	vec4 texel = texture(sampler2D(Texture, Sampler), fs_TexCoord);
    vec3 pixel = vec3(gl_FragCoord.xy, 1.0);
    vec2 clipUV = vec2(dot(_ClipU.xyz, pixel), dot(_ClipV.xyz, pixel));
    float clipAlpha = all(greaterThanEqual(clipUV, vec2(0))) && all(lessThanEqual(clipUV, vec2(1)))
        ? _ClipU.w * texture(sampler2D(AlphaMask, Sampler), clipUV).r : 0.0;
	float alpha = texel.a * fs_Color.a * clipAlpha;
	OutColor = vec4((texel * fs_Color * alpha).xyz, alpha);
}

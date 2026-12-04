//NOTE: THIS STRUCTURE MUST MATCH THE OUTPUT OF THE VERTEX SHADER EXACTLY WHEN USING MONOGAME
struct LINE_PS_INPUT
{
	float4 ScreenTexCoord : SV_Position;
	float3 polar : TEXCOORD0;
	float2 posModelSpace: TEXCOORD1;
	float2 tex   : TEXCOORD2;
	float2 joinCut : TEXCOORD3;
};

// Drops the pixels on the far side of a joint's bisector, which the neighbouring line of the polyline draws instead
// (LineVertexShader.fx instanceJoins), so each pixel is blended once. Every line and curve pixel shader calls it first.
void ClipJoins(LINE_PS_INPUT input)
{
	clip(input.joinCut.x);
	clip(-input.joinCut.y);
}

struct Color_Depth_Output
{
	float4 Color : COLOR;
	float1 Depth : SV_Depth;
};


uniform const texture Texture;

uniform const sampler ForegroundTextureSampler : register(s1) = sampler_state
{
	Texture = (Texture);
	MipFilter = LINEAR;
	MinFilter = LINEAR;
	MagFilter = LINEAR;
	AddressU = CLAMP;
	AddressV = CLAMP;
	AddressW = CLAMP;
};

/*Intended to only write to the Z-buffer so connected lines do not overlap in an ugly way*/
Color_Depth_Output DepthOnlyShader(LINE_PS_INPUT input)
{
	ClipJoins(input);
	Color_Depth_Output output;
	output.Color.a = 0;
	output.Color.rgb = float3(0, 0, 0);
	output.Depth = input.polar.z; // Use the polar.z value as depth
	return output;
}
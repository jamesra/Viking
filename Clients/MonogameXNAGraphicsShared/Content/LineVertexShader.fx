matrix viewProj;
float lineRadius;

// Per-line instance data:
float4 instanceData[200]; // (x0, y0, rho, theta)

// Per-line joints with the previous and next line of a polyline, in the line's model space (x along the line from P0):
// (start normal x, y, end normal x, y), each the unit normal of the angle bisector at that joint, or 0 for no joint.
// A pixel belongs to this line only on its own side of each bisector, so neighbouring lines never draw the same pixel:
// a translucent polyline no longer shows darker dots where the round ends overlapped. (user, 2026-12-04)
float4 instanceJoins[200];

float texture_x_start = 0;
float texture_x_end = 1;


struct LINE_VS_INPUT
{
	float3 pos : POSITION;
	float2 vertRhoTheta : NORMAL;
	float2 vertScaleTrans : TEXCOORD0;
	float instanceIndex : TEXCOORD1;
};


struct LINE_VS_OUTPUT 
{
	float4 position : POSITION;
	float3 polar : TEXCOORD0;
	float2 posModelSpace : TEXCOORD1;
	float2 tex   : TEXCOORD2;
	float2 joinCut : TEXCOORD3; // signed distances to the start and end bisectors; kept where x >= 0 and y <= 0
};

LINE_VS_OUTPUT LineVertexShader(LINE_VS_INPUT In)
{
    LINE_VS_OUTPUT Out;
	float4 pos = float4(In.pos, 1);
	float distanceToOriginNormalized = In.vertScaleTrans.y;
	int index = int(In.instanceIndex);
    float x0 = instanceData[index].x;
    float y0 = instanceData[index].y;
    float rho = instanceData[index].z;
    float theta = instanceData[index].w;

	// Scale X by lineRadius, and translate X by rho, in worldspace
	// based on what part of the line we're on
	float vertScale = In.vertScaleTrans.x; 
	pos.x *= (vertScale * lineRadius);
    pos.x += (distanceToOriginNormalized * rho);

	// Always scale Y by lineRadius regardless of what part of the line we're on
	pos.y *= lineRadius;

	// Now the vertex is adjusted for the line length and radius, and is 
	// ready for the usual world/view/projection transformation.

	// World matrix is rotate(theta) * translate(p0)
	matrix worldMatrix =
	{
		cos(theta), sin(theta), 0, 0,
		-sin(theta), cos(theta), 0, 0,
		0, 0, 1, 0,
		x0, y0, 0, 1
	};

	Out.position = mul(mul(pos, worldMatrix), viewProj);

	Out.tex = float2((distanceToOriginNormalized - texture_x_start) / (texture_x_end - texture_x_start),
					 (-In.pos[1] + 1) / 2.0);

	Out.posModelSpace.xy = pos.xy;

	// Linear in the position, so interpolating them per pixel is exact.
	float4 joins = instanceJoins[index];
	Out.joinCut = float2(dot(joins.xy, pos.xy), dot(joins.zw, pos.xy - float2(rho, 0)));

    Out.polar.xy = In.vertRhoTheta;
    Out.polar.z = distanceToOriginNormalized;

	return Out;
}
// Map colors of one tile per pixel, for the live world viewer (UI/LiveWorldViewer.cs, MapReader).
// After editing, compile the .fxb with a Windows SDK fxc:  Effects\build.ps1
sampler Types : register(s0);   // rg: tile type, 65535 without a tile. ba: wall type
sampler Extra : register(s1);   // r: liquid type + 1, 0 for none. g: tile paint. b: wall paint. a: background
sampler Tiles : register(s2);   // 256x256, indexed by type. Transparent: not on the map
sampler Walls : register(s3);   // Same for walls
sampler Misc : register(s4);    // 256x3: backgrounds, liquids, paints

float4 Paint(float4 color, float paint, float wall)
{
	float index = floor(paint * 255 + 0.5);
	if (index == 0)
		return color;
	float3 other = tex2D(Misc, float2((index + 0.5) / 256, 2.5 / 3)).rgb;
	// MapHelper.MapColor
	float larger = max(color.r, color.g);
	float strength = max(larger, color.b);
	float3 result = other * strength;
	if (index == 29)
		result = other * (min(larger, color.b) * 0.3);
	if (index == 30)
		result = (1 - color.rgb) * (1 - 0.5 * wall);
	return float4(result, 1);
}

float4 main(float2 uv : TEXCOORD0) : COLOR0
{
	float4 types = tex2D(Types, uv);
	float4 extra = tex2D(Extra, uv);
	// Every sample is taken, then chosen from: no branches around samples
	float4 tile = tex2D(Tiles, (types.rg * 255 + 0.5) / 256);
	float4 wall = tex2D(Walls, (types.ba * 255 + 0.5) / 256);
	float4 liquid = tex2D(Misc, float2((extra.r * 255 - 0.5) / 256, 1.5 / 3));
	float4 background = tex2D(Misc, float2((extra.a * 255 + 0.5) / 256, 0.5 / 3));

	float4 color = background;
	float paint = 0;
	float isWall = 0;
	if (wall.a > 0)
	{
		color = wall;
		paint = extra.b;
		isWall = 1;
	}
	if (extra.r > 0)
	{
		color = liquid;
		paint = 0;
	}
	if (tile.a > 0)
	{
		color = tile;
		paint = extra.g;
		isWall = 0;
	}
	return Paint(color, paint, isWall);
}

technique Map
{
	pass Color
	{
		PixelShader = compile ps_3_0 main();
	}
}

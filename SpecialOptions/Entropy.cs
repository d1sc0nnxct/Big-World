namespace BigWorld.SpecialOptions;

public class Entropy
{
	public int NewTile;
	public int NewWall;
	public int OldTile;
	public int OldWall;
	public byte PaintTile;
	public byte PaintWall;
	public UnifiedRandom Rand;
	public int SquareSize;
	public Dictionary<int, List<Tuple<int, int>>> Tiles;
	public Dictionary<int, List<Tuple<int, int>>> Walls;
	public int X;
	public int Y;

	public Entropy(int squareSize)
	{
		Tiles = new Dictionary<int, List<Tuple<int, int>>>();
		Walls = new Dictionary<int, List<Tuple<int, int>>>();
		Rand = new UnifiedRandom();
		NewTile = -1;
		NewWall = 0;
		OldTile = -1;
		OldWall = 0;
		PaintTile = (byte)Rand.Next(PaintID.IlluminantPaint + 1);
		PaintWall = (byte)Rand.Next(PaintID.IlluminantPaint + 1);
		SquareSize = squareSize;
		X = Rand.Next(Main.maxTilesX);
		Y = Rand.Next(Main.maxTilesY);
	}

	public Entropy(int squareSize, BinaryReader reader)
	{
		Tiles = null!;
		Walls = null!;
		Rand = null!;
		NewTile = reader.ReadInt32();
		NewWall = reader.ReadUInt16();
		OldTile = reader.ReadInt32();
		OldWall = reader.ReadUInt16();
		PaintTile = reader.ReadByte();
		PaintWall = reader.ReadByte();
		SquareSize = squareSize;
		X = reader.ReadInt32();
		Y = reader.ReadInt32();
	}

	public void ExtractData()
	{
		for (int i = 0; i < SquareSize; i++)
		{
			int x = (i + X) % Main.maxTilesX;
			for (int j = SquareSize - 1; j >= 0; j--)
			{
				int y = (j + Y) % Main.maxTilesY;
				Tile tile = Main.tile[x, y];
				List<Tuple<int, int>>? coords;
				if (tile.HasTile)
				{
					int type = tile.TileType;
					if (!TileReplacer.DontReplace(type))
					{
						if (!Tiles.TryGetValue(type, out coords))
						{
							coords = new List<Tuple<int, int>>();
							Tiles.Add(type, coords);
						}

						coords.Add(new Tuple<int, int>(x, y));
					}
				}

				ushort wall = tile.WallType;
				if (wall != 0)
				{
					if (!Walls.TryGetValue(wall, out coords))
					{
						coords = new List<Tuple<int, int>>();
						Walls.Add(wall, coords);
					}

					coords.Add(new Tuple<int, int>(x, y));
				}
			}
		}
	}

	private const int Tries = 20;

	public void RandomizeWalls()
	{
		if (Walls.Count == 0)
			return;
		for (int i = 0; i < Tries; i++)
		{
			int wall = Rand.Next(1, WallLoader.WallCount);
			if (Walls.ContainsKey(wall))
				continue;
			OldWall = Walls.Keys.ElementAt(Rand.Next(Walls.Count));
			NewWall = wall;
			return;
		}
	}

	public void RandomizeTiles()
	{
		if (Tiles.Count == 0)
			return;
		for (int i = 0; i < Tries; i++)
		{
			int tile = Rand.Next(TileLoader.TileCount);
			if (Tiles.ContainsKey(tile) || TileReplacer.DontReplace(tile))
				continue;
			OldTile = Tiles.Keys.ElementAt(Rand.Next(Tiles.Count));
			NewTile = tile;
			return;
		}
	}

	public void SendData()
	{
		if (Main.netMode == NetmodeID.Server &&
		    ((OldTile != -1 && NewTile != -1) || (OldWall != 0 && NewWall != 0)))
		{
			ModPacket modPacket = BigWorldMod.Instance.GetPacket();
			modPacket.Write((byte)PacketId.EntropyHappening);
			modPacket.Write(NewTile);
			modPacket.Write((ushort)NewWall);
			modPacket.Write(OldTile);
			modPacket.Write((ushort)OldWall);
			modPacket.Write(PaintTile);
			modPacket.Write(PaintWall);
			modPacket.Write(X);
			modPacket.Write(Y);
			modPacket.Send();
		}
	}

	public void ApplyChanges()
	{
		if (OldTile != -1 && NewTile != -1)
			foreach ((int x, int y) in Tiles[OldTile]
				         .Where(tuple => Framing.GetTileSafely(tuple.Item1, tuple.Item2).TileType == OldTile))
			{
				Tile tileSafely = Framing.GetTileSafely(x, y);
				tileSafely.TileType = (ushort)NewTile;
				WorldGen.DiamondTileFrame(x, y);
				if (OptionHelper.OptionsContains("Random.Painted"))
					tileSafely.TileColor = PaintTile;
			}

		if (OldWall != 0 && NewWall != 0)
			foreach ((int x, int y) in Walls[OldWall]
				         .Where(tuple => Framing.GetTileSafely(tuple.Item1, tuple.Item2).WallType == OldWall))
			{
				Tile tileSafely = Framing.GetTileSafely(x, y);
				tileSafely.WallType = (ushort)NewWall;
				WorldGen.SquareWallFrame(x, y);
				if (OptionHelper.OptionsContains("Random.Painted"))
					tileSafely.WallColor = PaintWall;
			}
	}

	public override string ToString()
	{
		return base.ToString() + "\n" +
		       "x = " + X + ", y = " + Y + "\n" +
		       "oldTile = " + OldTile + ", newTile = " + NewTile +
		       "oldWall = " + OldWall + ", newWall = " + NewWall;
	}

	public string Values()
	{
		string s = "";
		foreach (KeyValuePair<int, List<Tuple<int, int>>> keyValuePair in Tiles)
		{
			s += keyValuePair.Key + "\n{\n";
			foreach ((int x, int y) in keyValuePair.Value)
			{
				s += "(" + x + ", " + y + ") : ";
				Tile tile = Framing.GetTileSafely(x, y);
				s += tile + "\n";
			}

			s += "}\n";
		}

		return s;
	}

	public static void StartEntropy()
	{
		if (OptionHelper.OptionsContains("Entropy") && Main.netMode != NetmodeID.MultiplayerClient)
			DoEntropy();
	}

	public static void DoEntropy()
	{
		Entropy entropy = new(500);
		entropy.ExtractData();
		entropy.RandomizeTiles();
		entropy.RandomizeWalls();
		entropy.SendData();
		entropy.ApplyChanges();
	}

	public void TreatTiles()
	{
		bool painted = OptionHelper.OptionsContains("Random.Painted");
		for (int i = 0; i < SquareSize; i++)
		{
			int x = (i + X) % Main.maxTilesX;
			for (int j = 0; j < SquareSize; j++)
			{
				int y = (j + Y) % Main.maxTilesY;
				Tile tile = Main.tile[x, y];
				if (tile.HasTile && tile.TileType == OldTile && NewTile != -1)
				{
					tile.TileType = (ushort)NewTile;
					if (painted)
						tile.TileColor = PaintTile;
				}

				if (OldWall != 0 && tile.WallType == OldWall && NewWall != 0)
				{
					tile.WallType = (ushort)NewWall;
					if (painted)
						tile.WallColor = PaintWall;
				}
			}
		}

		for (int i = 0; i < SquareSize; i++)
		for (int j = 0; j < SquareSize; j++)
		{
			int x = (i + X) % Main.maxTilesX, y = (j + Y) % Main.maxTilesY;
			WorldGen.TileFrame(x, y);
			Framing.WallFrame(x, y);
		}
	}
}
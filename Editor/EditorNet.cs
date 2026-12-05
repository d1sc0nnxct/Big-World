using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace BigWorld.Editor;

/// <summary>
/// Editing a world together. A server started for it ("Edit in Editor" while hosting, or -bigworldedit) keeps the world
/// still and sends every client all of it, nearest first. Clients send what they change; the server checks it, applies
/// it and sends it to everyone (also back to the sender, so that all end up with the same world).
/// </summary>
public class EditorNet : ModSystem
{
	private const string Variable = "BIGWORLD_EDIT";

	private enum Message : byte { Cells, Chest, Sign, Entity, NPC, Cursor, Save, Simulate }

	/// <summary>The server edits its world: on a client, the one it is in</summary>
	public static bool Editing { get; private set; }

	public static bool Online => Main.netMode == NetmodeID.MultiplayerClient && WorldEditor.Session;

	/// <summary>The next server hosted from the menu edits its world</summary>
	public static bool HostEditing;

	private static Hook? PlayGameHook;
	private static readonly MethodInfo UpdateServer = typeof(Main).GetMethod("UpdateServer", BindingFlags.Static | BindingFlags.NonPublic)!;
	private static readonly MethodInfo UpdateClient = typeof(Main).GetMethod("UpdateClient", BindingFlags.Static | BindingFlags.NonPublic)!;

	public override void Load()
	{
		if (Main.dedServ)
		{
			On_Main.DoUpdateInWorld += ServerUpdate;
			return;
		}

		On_WorldSections.SetSectionLoaded_int_int += (orig, self, x, y) =>
		{
			orig(self, x, y);
			if (WorldEditor.Session)
				EditorMap.Touch(new Rectangle(x * Main.sectionWidth, y * Main.sectionHeight, Main.sectionWidth, Main.sectionHeight));
		};
		// Hosting a world plainly: the server it starts does not edit it
		PlayGameHook = new Hook(typeof(UIWorldListItem).GetMethod("PlayGame", BindingFlags.Instance | BindingFlags.NonPublic)!,
			(Action<UIWorldListItem, UIMouseEvent, UIElement> orig, UIWorldListItem self, UIMouseEvent evt, UIElement element) =>
			{
				Environment.SetEnvironmentVariable(Variable, HostEditing ? "1" : null); // The server's process gets it
				HostEditing = false;
				orig(self, evt, element);
			});
	}

	public override void Unload()
	{
		PlayGameHook?.Dispose();
	}

	public override void OnWorldLoad()
	{
		if (Main.dedServ)
			Editing = Environment.GetEnvironmentVariable(Variable) == "1" || Program.LaunchParameters.ContainsKey("-bigworldedit");
		Sent = new bool[256][,];
	}

	public override void OnWorldUnload()
	{
		Editing = false;
		WorldEditor.Simulating = false;
		Runs.Clear();
		Cells.Clear();
		OldChests = null;
		Cursors.Clear();
	}

	public override void NetSend(BinaryWriter writer)
	{
		writer.Write(Editing);
		writer.Write(WorldEditor.Simulating);
		writer.Write((byte)WorldEditor.Speed);
	}

	public override void NetReceive(BinaryReader reader)
	{
		Editing = reader.ReadBoolean();
		WorldEditor.Simulating = reader.ReadBoolean();
		WorldEditor.Speed = reader.ReadByte();
	}

	private static ModPacket Packet(Message message)
	{
		ModPacket packet = BigWorldMod.Instance.GetPacket();
		packet.Write((byte)PacketId.Editor);
		packet.Write((byte)message);
		return packet;
	}

	#region Server

	/// <summary>Sections of each client whose chests' contents were sent</summary>
	private static bool[][,] Sent = new bool[256][,];

	/// <summary>Still unless simulated. Still talks to the clients and sends them the world</summary>
	private static void ServerUpdate(On_Main.orig_DoUpdateInWorld orig, Main self, Stopwatch sw)
	{
		if (!Editing)
		{
			orig(self, sw);
			return;
		}

		if (WorldEditor.Simulating)
		{
			// Like on a client: the players are ghosts at their cameras
			foreach (Player player in Main.player)
				player.ghost = true;
			try
			{
				for (int i = 0; i < WorldEditor.Speed; i++)
					orig(self, sw);
			}
			finally
			{
				foreach (Player player in Main.player)
					player.ghost = false;
			}
		}
		else
		{
			UpdateServer.Invoke(null, null);
		}

		for (int i = 0; i < Main.maxPlayers; i++)
			SendWorld(i);
	}

	/// <summary>The nearest section the client does not have, and the contents of the chests in those it has</summary>
	private static void SendWorld(int client)
	{
		RemoteClient remote = Netplay.Clients[client];
		if (!remote.IsActive || remote.State != 10 || !Main.player[client].active)
		{
			Sent[client] = null!;
			return;
		}

		bool[,] sent = Sent[client] ??= new bool[Main.maxSectionsX, Main.maxSectionsY];
		Point at = Main.player[client].Center.ToTileCoordinates();
		int sx = Math.Clamp(at.X / Main.sectionWidth, 0, Main.maxSectionsX - 1), sy = Math.Clamp(at.Y / Main.sectionHeight, 0, Main.maxSectionsY - 1);
		Point? nearest = null;
		long best = long.MaxValue;
		for (int x = 0; x < Main.maxSectionsX; x++)
		for (int y = 0; y < Main.maxSectionsY; y++)
		{
			if (remote.TileSections[x, y])
			{
				if (!sent[x, y])
				{
					sent[x, y] = true;
					SendContents(client, x, y);
				}

				continue;
			}

			long distance = (long)(x - sx) * (x - sx) + (long)(y - sy) * (y - sy);
			if (distance < best)
				(best, nearest) = (distance, new Point(x, y));
		}

		if (nearest is { } section)
			NetMessage.SendSection(client, section.X, section.Y); // Its chests' contents the next time
	}

	private static void SendContents(int client, int sectionX, int sectionY)
	{
		Rectangle area = new(sectionX * Main.sectionWidth, sectionY * Main.sectionHeight, Main.sectionWidth, Main.sectionHeight);
		for (int i = 0; i < Main.chest.Length; i++)
			if (Main.chest[i] is { } chest && area.Contains(chest.x, chest.y))
				SendChest(i, chest.x, chest.y, chest, client);
		for (int i = 0; i < Main.sign.Length; i++)
			if (Main.sign[i] is { } sign && area.Contains(sign.x, sign.y))
				SendSign(i, sign.x, sign.y, sign.text, client);
		foreach (TileEntity entity in TileEntity.ByID.Values)
			if (area.Contains(WideWorldPoints.Fix(entity.Position.X), WideWorldPoints.Fix(entity.Position.Y)))
				SendEntity(entity, client);
	}

	#endregion

	#region Receiving

	public static void Receive(BinaryReader reader, int from)
	{
		Message message = (Message)reader.ReadByte();
		bool server = Main.netMode == NetmodeID.Server;
		if (server && !Editing)
			return;
		switch (message)
		{
			case Message.Cells:
				ReceiveCells(reader, from);
				break;
			case Message.Chest:
			{
				(int index, int x, int y) = (reader.ReadInt16(), reader.ReadInt32(), reader.ReadInt32());
				Chest? chest = reader.ReadBoolean() ? ReadChest(reader, x, y) : null;
				int put = Put(Main.chest, index, x, y, chest, c => (c.x, c.y));
				if (server)
					SendChest(put, x, y, chest, -1, put == index ? from : -1);
				break;
			}
			case Message.Sign:
			{
				(int index, int x, int y) = (reader.ReadInt16(), reader.ReadInt32(), reader.ReadInt32());
				Sign? sign = reader.ReadBoolean() ? new Sign { x = x, y = y, text = reader.ReadString() } : null;
				int put = Put(Main.sign, index, x, y, sign, s => (s.x, s.y));
				if (server)
					SendSign(put, x, y, sign?.text, -1, put == index ? from : -1);
				break;
			}
			case Message.Entity:
				ReceiveEntity(reader, from);
				break;
			case Message.NPC when server:
				ReceiveNPC(reader);
				break;
			case Message.Cursor:
			{
				int player = server ? from : reader.ReadByte();
				Vector2 at = new(reader.ReadSingle(), reader.ReadSingle());
				if (server)
				{
					Main.player[from].Center = at; // The sections sent first are around it
					ModPacket packet = Packet(Message.Cursor);
					packet.Write((byte)from);
					packet.Write(at.X);
					packet.Write(at.Y);
					packet.Send(-1, from);
				}
				else
				{
					Cursors[player] = at;
				}

				break;
			}
			case Message.Save when server:
				WorldFile.SaveWorld();
				ChatHelper.BroadcastChatMessage(NetworkText.FromKey("Mods.BigWorld.Editor.Saved"), Color.White);
				break;
			case Message.Simulate when server:
				WorldEditor.Simulating = reader.ReadBoolean();
				WorldEditor.Speed = Math.Clamp((int)reader.ReadByte(), 1, 16);
				NetMessage.SendData(MessageID.WorldData);
				break;
		}
	}

	/// <summary>Taken out where it was, put in at an index (another one if that is taken on the server). Returns where it went</summary>
	private static int Put<T>(T?[] all, int index, int x, int y, T? value, Func<T, (int, int)> place) where T : class
	{
		int at = Array.FindIndex(all, other => other != null && place(other) == (x, y));
		if (value == null)
		{
			if (at >= 0)
				all[at] = null;
			return index;
		}

		if (Main.netMode == NetmodeID.Server)
			index = at >= 0 ? at : index >= 0 && index < all.Length && all[index] == null ? index : Array.IndexOf(all, null);
		if (index < 0 || index >= all.Length)
			return -1;
		if (at >= 0 && at != index)
			all[at] = null;
		// A client's own one, not taken in yet, moves away
		if (all[index] is { } other && place(other) != (x, y) && Array.IndexOf(all, null) is >= 0 and var free)
			all[free] = other;
		all[index] = value;
		return index;
	}

	private static Chest ReadChest(BinaryReader reader, int x, int y)
	{
		Chest chest = new() { x = x, y = y, name = reader.ReadString() };
		chest.item = new Item[reader.ReadByte()];
		for (int i = 0; i < chest.item.Length; i++)
			chest.item[i] = ItemIO.Receive(reader, true);
		return chest;
	}

	private static void ReceiveEntity(BinaryReader reader, int from)
	{
		(int id, int x, int y) = (reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32());
		byte[] data = reader.ReadBytes(reader.ReadInt32());
		Point16 place = new(x, y);
		if (TileEntity.ByPosition.Remove(place, out TileEntity? old))
			TileEntity.ByID.Remove(old.ID);
		if (data.Length == 0)
		{
			if (Main.netMode == NetmodeID.Server)
				SendEntity(id, x, y, data, -1, from);
			return;
		}

		TileEntity entity;
		try
		{
			entity = TileEntity.Read(new BinaryReader(new MemoryStream(data)));
		}
		catch (Exception exception)
		{
			BigWorldMod.Instance.Logger.Warn("Editor: a tile entity could not be read", exception);
			return;
		}

		entity.Position = place;
		if (Main.netMode == NetmodeID.Server)
			id = old?.ID ?? TileEntity.AssignNewID();
		else if (TileEntity.ByID.TryGetValue(id, out TileEntity? other))
			TileEntity.ByID[other.ID = TileEntity.AssignNewID()] = other; // Its own, not taken in yet
		entity.ID = id;
		TileEntity.TileEntitiesNextID = Math.Max(TileEntity.TileEntitiesNextID, id + 1);
		TileEntity.ByID[id] = entity;
		TileEntity.ByPosition[place] = entity;
		if (Main.netMode == NetmodeID.Server)
			SendEntity(id, x, y, data);
	}

	private static void ReceiveNPC(BinaryReader reader)
	{
		bool erase = reader.ReadBoolean();
		Vector2 at = new(reader.ReadSingle(), reader.ReadSingle());
		int type = reader.ReadInt32(), facing = reader.ReadSByte();
		List<int> changed = new();
		if (erase)
		{
			for (int i = 0; i < Main.maxNPCs; i++)
				if (Main.npc[i].active && Main.npc[i].Hitbox.Contains(at.ToPoint()))
				{
					Main.npc[i].active = false;
					changed.Add(i);
				}
		}
		else if (type > 0 && type < NPCLoader.NPCCount)
		{
			int index = NPC.NewNPC(new EntitySource_WorldGen(), (int)at.X, (int)at.Y, type);
			if (index < Main.maxNPCs)
			{
				Main.npc[index].direction = Main.npc[index].spriteDirection = facing;
				changed.Add(index);
			}
		}

		// To each client: far ones are otherwise only sent to those near
		foreach (int index in changed)
			for (int client = 0; client < Main.maxPlayers; client++)
				if (Netplay.Clients[client].IsActive)
					NetMessage.SendData(MessageID.SyncNPC, client, -1, null, index);
	}

	#endregion

	#region Tiles

	/// <summary>Columns of tiles changed here, still to send: each is sent as it is then</summary>
	private static readonly Queue<(int x, int y, int count)> Runs = new();

	private static readonly HashSet<Point> Cells = new(PointHash.Use);
	private const int TilesInPacket = 2500, PacketsInFrame = 8;

	public static void Changed(int x, int y)
	{
		if (Online)
			Cells.Add(new Point(x, y));
	}

	public static void Changed(Rectangle area)
	{
		if (!Online)
			return;
		for (int x = area.Left; x < area.Right; x++)
		for (int y = area.Top; y < area.Bottom; y += TilesInPacket)
			Runs.Enqueue((x, y, Math.Min(TilesInPacket, area.Bottom - y)));
	}

	private static void SendCells()
	{
		if (Cells.Count > 0)
		{
			(int x, int y, int count)? run = null;
			foreach (Point cell in Cells.OrderBy(cell => cell.X).ThenBy(cell => cell.Y))
			{
				if (run is { } last && last.x == cell.X && last.y + last.count == cell.Y && last.count < TilesInPacket)
				{
					run = (last.x, last.y, last.count + 1);
					continue;
				}

				if (run != null)
					Runs.Enqueue(run.Value);
				run = (cell.X, cell.Y, 1);
			}

			Runs.Enqueue(run!.Value);
			Cells.Clear();
		}

		for (int packets = 0; packets < PacketsInFrame && Runs.Count > 0; packets++)
		{
			List<(int x, int y, int count)> runs = new();
			int tiles = 0;
			while (Runs.Count > 0 && tiles + Runs.Peek().count <= TilesInPacket && runs.Count < 1000) // Under 64 KB
			{
				runs.Add(Runs.Dequeue());
				tiles += runs[^1].count;
			}

			SendCells(runs, null, -1, -1);
		}
	}

	/// <param name="data">Already made (relayed by the server), or read from the world</param>
	private static void SendCells(List<(int x, int y, int count)> runs, byte[]? data, int to, int except)
	{
		if (data == null)
		{
			using MemoryStream stream = new();
			using (DeflateStream deflate = new(stream, CompressionLevel.Fastest, true))
			using (BinaryWriter writer = new(deflate))
			{
				writer.Write(runs.Count);
				foreach ((int x, int y, int count) in runs)
				{
					writer.Write(x);
					writer.Write(y);
					writer.Write((ushort)count);
					for (int i = 0; i < count; i++)
					{
						TileCopy tile = WorldGen.InWorld(x, y + i) ? TileCopy.Of(x, y + i) : default;
						writer.Write(MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref tile, 1)));
					}
				}
			}

			data = stream.ToArray();
		}

		ModPacket packet = Packet(Message.Cells);
		packet.Write(data.Length);
		packet.Write(data);
		packet.Send(to, except);
	}

	private static void ReceiveCells(BinaryReader reader, int from)
	{
		byte[] data = reader.ReadBytes(reader.ReadInt32());
		List<(int x, int y, TileCopy[] tiles)> runs = new();
		int size = Unsafe.SizeOf<TileCopy>(), total = 0;
		try
		{
			using BinaryReader tiles = new(new DeflateStream(new MemoryStream(data), CompressionMode.Decompress));
			for (int left = tiles.ReadInt32(); left > 0; left--)
			{
				int x = tiles.ReadInt32(), y = tiles.ReadInt32(), count = tiles.ReadUInt16();
				total += count;
				if (total > TilesInPacket * 4)
					return;
				TileCopy[] run = new TileCopy[count];
				for (int i = 0; i < count; i++)
				{
					run[i] = MemoryMarshal.Read<TileCopy>(tiles.ReadBytes(size));
					// Checked: a client can send anything
					if (run[i].Type.Type >= TileLoader.TileCount || run[i].Wall.Type >= WallLoader.WallCount)
						return;
				}

				runs.Add((x, y, run));
			}
		}
		catch (Exception exception)
		{
			BigWorldMod.Instance.Logger.Warn("Editor: tiles from the network could not be read", exception);
			return;
		}

		List<Point> changed = new();
		foreach ((int x, int y, TileCopy[] run) in runs)
		{
			for (int i = 0; i < run.Length; i++)
				if (WorldGen.InWorld(x, y + i))
				{
					run[i].To(x, y + i);
					changed.Add(new Point(x, y + i));
				}

			if (!Main.dedServ)
				EditorMap.Touch(new Rectangle(x, y, 1, run.Length));
		}

		// Its neighbors take shapes that fit: the same everywhere
		EditorTools.Frame(changed);
		if (Main.netMode == NetmodeID.Server)
			SendCells(null!, data, -1, -1);
	}

	#endregion

	#region Objects

	// What they were before they changed here
	private static Chest?[]? OldChests;
	private static Sign?[] OldSigns = Array.Empty<Sign>();
	private static Dictionary<int, TileEntity> OldEntities = new();

	/// <summary>Before chests, signs or tile entities change here</summary>
	public static void ObjectsChange()
	{
		if (!Online || OldChests != null)
			return;
		OldChests = (Chest?[])Main.chest.Clone();
		OldSigns = Main.sign.Select(sign => sign == null ? null : new Sign { x = sign.x, y = sign.y, text = sign.text }).ToArray();
		OldEntities = new Dictionary<int, TileEntity>(TileEntity.ByID);
	}

	/// <summary>What changed since</summary>
	private static void SendObjects()
	{
		if (OldChests == null)
			return;
		for (int i = 0; i < Main.chest.Length; i++)
		{
			Chest? was = OldChests[i], now = Main.chest[i];
			if (was == now)
				continue;
			if (was != null && Chest.FindChest(was.x, was.y) < 0)
				SendChest(-1, was.x, was.y, null);
			if (now != null)
				SendChest(i, now.x, now.y, now);
		}

		for (int i = 0; i < Main.sign.Length; i++)
		{
			Sign? was = OldSigns[i], now = Main.sign[i];
			if (was?.x == now?.x && was?.y == now?.y && was?.text == now?.text)
				continue;
			if (was != null && !Array.Exists(Main.sign, sign => sign != null && sign.x == was.x && sign.y == was.y))
				SendSign(-1, was.x, was.y, null);
			if (now != null)
				SendSign(i, now.x, now.y, now.text);
		}

		foreach ((int id, TileEntity entity) in OldEntities)
			if (TileEntity.ByID.GetValueOrDefault(id) != entity && !TileEntity.ByPosition.ContainsKey(entity.Position))
				SendEntity(id, WideWorldPoints.Fix(entity.Position.X), WideWorldPoints.Fix(entity.Position.Y), Array.Empty<byte>());
		foreach ((int id, TileEntity entity) in TileEntity.ByID)
			if (OldEntities.GetValueOrDefault(id) != entity)
				SendEntity(entity);
		OldChests = null;
	}

	private static void SendChest(int index, int x, int y, Chest? chest, int to = -1, int except = -1)
	{
		ModPacket packet = Packet(Message.Chest);
		packet.Write((short)index);
		packet.Write(x);
		packet.Write(y);
		packet.Write(chest != null);
		if (chest != null)
		{
			packet.Write(chest.name ?? "");
			packet.Write((byte)chest.item.Length);
			foreach (Item? item in chest.item)
				ItemIO.Send(item ?? new Item(), packet, true);
		}

		packet.Send(to, except);
	}

	private static void SendSign(int index, int x, int y, string? text, int to = -1, int except = -1)
	{
		ModPacket packet = Packet(Message.Sign);
		packet.Write((short)index);
		packet.Write(x);
		packet.Write(y);
		packet.Write(text != null);
		if (text != null)
			packet.Write(text);
		packet.Send(to, except);
	}

	private static void SendEntity(TileEntity entity, int to = -1)
	{
		using MemoryStream stream = new();
		using (BinaryWriter writer = new(stream))
			TileEntity.Write(writer, entity);
		SendEntity(entity.ID, WideWorldPoints.Fix(entity.Position.X), WideWorldPoints.Fix(entity.Position.Y), stream.ToArray(), to);
	}

	/// <param name="data">Empty: removed</param>
	private static void SendEntity(int id, int x, int y, byte[] data, int to = -1, int except = -1)
	{
		ModPacket packet = Packet(Message.Entity);
		packet.Write(id);
		packet.Write(x);
		packet.Write(y);
		packet.Write(data.Length);
		packet.Write(data);
		packet.Send(to, except);
	}

	#endregion

	#region Client

	private static readonly Dictionary<int, Vector2> Cursors = new();
	private static int Frames;

	/// <summary>Each frame, after the mouse and keys</summary>
	public static void Update(Vector2 mouse)
	{
		if (!Online)
			return;
		SendObjects();
		SendCells();
		if (++Frames % 6 != 0)
			return;
		ModPacket packet = Packet(Message.Cursor);
		packet.Write(mouse.X);
		packet.Write(mouse.Y);
		packet.Send();
	}

	/// <summary>Talks to the server while the world stands still</summary>
	public static void Still() => UpdateClient.Invoke(null, null);

	public static void PlaceNPC(Vector2 at, bool erase, int type, int facing)
	{
		ModPacket packet = Packet(Message.NPC);
		packet.Write(erase);
		packet.Write(at.X);
		packet.Write(at.Y);
		packet.Write(type);
		packet.Write((sbyte)facing);
		packet.Send();
	}

	public static void Save() => Packet(Message.Save).Send();

	public static void Simulate(bool on)
	{
		ModPacket packet = Packet(Message.Simulate);
		packet.Write(on);
		packet.Write((byte)WorldEditor.Speed);
		packet.Send();
	}

	/// <summary>The others' names at their mouses</summary>
	public static void Draw(SpriteBatch spriteBatch)
	{
		if (!Online)
			return;
		Matrix view = WorldEditor.View(out Vector2 position);
		foreach ((int index, Vector2 at) in Cursors)
		{
			Player player = Main.player[index];
			if (!player.active || index == Main.myPlayer)
				continue;
			Vector2 screen = Vector2.Transform(at - position, view);
			spriteBatch.Draw(TextureAssets.MagicPixel.Value, new Rectangle((int)screen.X - 3, (int)screen.Y - 3, 6, 6), Main.teamColor[player.team]);
			Utils.DrawBorderString(spriteBatch, player.name, screen + new Vector2(8, 4), Color.White, 0.8f);
		}
	}

	#endregion
}

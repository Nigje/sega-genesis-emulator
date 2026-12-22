using System.Buffers.Binary;

namespace SegaGenisius.GenisiusEngine.Formats;

/// <summary>
/// Sega Genisius object format handler.
/// Objects define game entities: player, enemies, items, NPCs, etc.
/// Each object has animations, AI behavior, collision data, and interaction rules.
/// </summary>
public sealed class GenisiusObject
{
    public int Id { get; }
    public string Name { get; }
    public List<Animation> Animations { get; }
    public List<BehaviorScript> Behaviors { get; }
    public int HitboxX { get; private init; }
    public int HitboxY { get; private init; }
    public int HitboxWidth { get; private init; }
    public int HitboxHeight { get; private init; }
    public byte Speed { get; private init; }
    public byte JumpPower { get; private init; }
    public bool IsPlayer { get; private init; }
    public bool IsEnemy { get; private init; }
    public bool IsItem { get; private init; }

    public GenisiusObject(int id, string name, List<Animation>? animations = null, List<BehaviorScript>? behaviors = null)
    {
        Id = id;
        Name = name;
        Animations = animations ?? new List<Animation>();
        Behaviors = behaviors ?? new List<BehaviorScript>();
    }

    /// <summary>
    /// Loads a Genisius object definition file.
    /// Format: Header + Animation data + Behavior scripts.
    /// </summary>
    public static GenisiusObject Load(ReadOnlySpan<byte> data, int objectId, string name = "Object")
    {
        if (data.Length < 24)
            throw new ArgumentException("Invalid Genisius object: too short", nameof(data));

        // Header (24 bytes):
        // 0x00-0x03: Magic ("GOBJ")
        // 0x04-0x05: Object ID
        // 0x06-0x07: Animation count
        // 0x08-0x0B: Animation data offset
        // 0x0C-0x0F: Behavior script offset
        // 0x10-0x11: Hitbox X
        // 0x12-0x13: Hitbox Y
        // 0x14-0x15: Hitbox width
        // 0x16-0x17: Hitbox height
        // 0x18: Speed
        // 0x19: Jump power
        // 0x1A: Flags (player=bit0, enemy=bit1, item=bit2)
        // 0x1B-0x1F: Reserved

        string? magic = System.Text.Encoding.ASCII.GetString(data[0..4]);
        if (magic != "GOBJ")
            throw new ArgumentException("Not a valid Genisius object file", nameof(data));

        int objId = BinaryPrimitives.ReadUInt16LittleEndian(data[4..6]);
        int animCount = BinaryPrimitives.ReadUInt16LittleEndian(data[6..8]);
        uint animOffset = BinaryPrimitives.ReadUInt32LittleEndian(data[8..12]);
        uint behaviorOffset = BinaryPrimitives.ReadUInt32LittleEndian(data[12..16]);

        int hitboxX = BinaryPrimitives.ReadUInt16LittleEndian(data[16..18]);
        int hitboxY = BinaryPrimitives.ReadUInt16LittleEndian(data[18..20]);
        int hitboxW = BinaryPrimitives.ReadUInt16LittleEndian(data[20..22]);
        int hitboxH = BinaryPrimitives.ReadUInt16LittleEndian(data[22..24]);

        byte speed = data[24];
        byte jumpPower = data[25];
        byte flags = data[26];

        bool isPlayer = (flags & 0x01) != 0;
        bool isEnemy = (flags & 0x02) != 0;
        bool isItem = (flags & 0x04) != 0;

        // Parse animations
        List<Animation> animations = new();
        int animPos = (int)animOffset;

        for (int i = 0; i < animCount && animPos + 12 <= data.Length; i++)
        {
            byte animId = data[animPos];
            byte frameCount = data[animPos + 1];
            byte frameRate = data[animPos + 2];
            ushort frameOffset = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(animPos + 4, 2));
            sbyte offsetX = (sbyte)data[animPos + 6];
            sbyte offsetY = (sbyte)data[animPos + 7];

            animations.Add(new Animation(animId, frameCount, frameRate, frameOffset, offsetX, offsetY));
            animPos += 12;
        }

        // Parse behavior scripts
        List<BehaviorScript> behaviors = new();
        int behPos = (int)behaviorOffset;

        while (behPos + 4 <= data.Length)
        {
            byte behType = data[behPos];
            ushort behOffset = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(behPos + 1, 2));
            byte behLength = data[behPos + 3];

            behaviors.Add(new BehaviorScript(behType, behOffset, behLength));
            behPos += 4 + behLength;
        }

        return new GenisiusObject(objId, name, animations, behaviors)
        {
            HitboxX = hitboxX,
            HitboxY = hitboxY,
            HitboxWidth = hitboxW,
            HitboxHeight = hitboxH,
            Speed = speed,
            JumpPower = jumpPower,
            IsPlayer = isPlayer,
            IsEnemy = isEnemy,
            IsItem = isItem
        };
    }

    /// <summary>
    /// Gets the current animation frame data.
    /// </summary>
    public byte[] GetAnimationFrame(int animId, int frame)
    {
        var anim = Animations.FirstOrDefault(a => a.Id == animId);
        if (anim == null || frame >= anim.FrameCount)
            return Array.Empty<byte>();

        // In a real implementation, this would return the actual frame bitmap data
        return Array.Empty<byte>();
    }
}

/// <summary>
/// An animation sequence for a Genisius object.
/// </summary>
public sealed class Animation
{
    public byte Id { get; }
    public byte FrameCount { get; }
    public byte FrameRate { get; } // Frames per second
    public ushort FrameOffset { get; } // Offset to frame data
    public sbyte OffsetX { get; } // Horizontal offset for rendering
    public sbyte OffsetY { get; } // Vertical offset for rendering

    public Animation(byte id, byte frameCount, byte frameRate, ushort frameOffset, sbyte offsetX = 0, sbyte offsetY = 0)
    {
        Id = id;
        FrameCount = frameCount;
        FrameRate = frameRate;
        FrameOffset = frameOffset;
        OffsetX = offsetX;
        OffsetY = offsetY;
    }

    public override string ToString() => $"Anim(Id={Id}, Frames={FrameCount}, Rate={FrameRate})";
}

/// <summary>
/// AI behavior script for a Genisius object.
/// </summary>
public sealed class BehaviorScript
{
    public byte Type { get; } // Patrol, Chase, Attack, Idle, etc.
    public ushort ScriptOffset { get; }
    public byte Length { get; }

    public BehaviorScript(byte type, ushort scriptOffset, byte length)
    {
        Type = type;
        ScriptOffset = scriptOffset;
        Length = length;
    }

    public string TypeName => Type switch
    {
        0 => "IDLE",
        1 => "PATROL",
        2 => "CHASE",
        3 => "ATTACK",
        4 => "FLEE",
        5 => "JUMP",
        6 => "SIT",
        _ => $"BEHAVIOR_{Type}"
    };

    public override string ToString() => $"Behavior({TypeName}, Offset={ScriptOffset})";
}

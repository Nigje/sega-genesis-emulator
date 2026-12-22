using System.Buffers.Binary;

namespace SegaGenisius.GenisiusEngine.Formats;

/// <summary>
/// Sega Genisius script file parser.
/// Genisius games use a custom bytecode scripting language for game logic,
/// dialog, events, and cutscenes.
/// </summary>
public sealed class GenisiusScript
{
    public string Title { get; }
    public List<ScriptCommand> Commands { get; }
    public Dictionary<string, object> Variables { get; }
    public List<string> Strings { get; }

    public GenisiusScript(string title, List<ScriptCommand>? commands = null, Dictionary<string, object>? variables = null, List<string>? strings = null)
    {
        Title = title;
        Commands = commands ?? new List<ScriptCommand>();
        Variables = variables ?? new Dictionary<string, object>();
        Strings = strings ?? new List<string>();
    }

    /// <summary>
    /// Loads a Genisius script file.
    /// Format: Header (16 bytes) + String table + Command list.
    /// </summary>
    public static GenisiusScript Load(ReadOnlySpan<byte> data)
    {
        if (data.Length < 16)
            throw new ArgumentException("Invalid Genisius script: too short", nameof(data));

        // Header:
        // 0x00-0x03: Magic ("GSCR")
        // 0x04-0x05: Version (major.minor)
        // 0x06-0x07: String table offset
        // 0x08-0x0B: Command list offset
        // 0x0C-0x0F: Reserved

        string? magic = System.Text.Encoding.ASCII.GetString(data[0..4]);
        if (magic != "GSCR")
            throw new ArgumentException("Not a valid Genisius script file", nameof(data));

        ushort versionMajor = BinaryPrimitives.ReadUInt16LittleEndian(data[4..6]);
        ushort versionMinor = BinaryPrimitives.ReadUInt16LittleEndian(data[6..8]);
        uint stringOffset = BinaryPrimitives.ReadUInt32LittleEndian(data[8..12]);
        uint commandOffset = BinaryPrimitives.ReadUInt32LittleEndian(data[12..16]);

        // Parse string table
        List<string> strings = new();
        int strPos = (int)stringOffset;
        while (strPos < data.Length)
        {
            int strLen = data[strPos++];
            if (strLen == 0) break;

            string? str = System.Text.Encoding.ASCII.GetString(data.Slice(strPos, strLen));
            strings.Add(str);
            strPos += strLen;
        }

        // Parse commands
        List<ScriptCommand> commands = new();
        int cmdPos = (int)commandOffset;

        while (cmdPos < data.Length)
        {
            byte commandId = data[cmdPos++];
            ScriptCommand cmd = ParseCommand(commandId, data, ref cmdPos);
            commands.Add(cmd);
        }

        return new GenisiusScript($"Script v{versionMajor}.{versionMinor}", commands, new Dictionary<string, object>(), strings);
    }

    private static ScriptCommand ParseCommand(byte commandId, ReadOnlySpan<byte> data, ref int pos)
    {
        List<object> operands = new();

        switch (commandId)
        {
            case 0x00: // NOP
                break;
            case 0x01: // SET var, value
                operands.Add(data[pos++]); // var index
                operands.Add(data[pos++]); // value
                break;
            case 0x02: // SET_VAR var_index, value
                operands.Add(data[pos++]);
                operands.Add(data[pos++]);
                break;
            case 0x03: // CMP var, value
                operands.Add(data[pos++]);
                operands.Add(data[pos++]);
                break;
            case 0x04: // JZ offset
                operands.Add(BinaryPrimitives.ReadUInt16LittleEndian(data[pos..(pos + 2)]));
                pos += 2;
                break;
            case 0x05: // JNZ offset
                operands.Add(BinaryPrimitives.ReadUInt16LittleEndian(data[pos..(pos + 2)]));
                pos += 2;
                break;
            case 0x06: // CALL sub_id
                operands.Add(data[pos++]);
                break;
            case 0x07: // RETURN
                break;
            case 0x08: // SHOW_SPRITE sprite_id, x, y
                operands.Add(data[pos++]); // sprite_id
                operands.Add(BinaryPrimitives.ReadUInt16LittleEndian(data[pos..(pos + 2)])); // x
                pos += 2;
                operands.Add(BinaryPrimitives.ReadUInt16LittleEndian(data[pos..(pos + 2)])); // y
                pos += 2;
                break;
            case 0x09: // HIDE_SPRITE sprite_id
                operands.Add(data[pos++]);
                break;
            case 0x0A: // SET_SCROLL x, y
                operands.Add(BinaryPrimitives.ReadUInt16LittleEndian(data[pos..(pos + 2)]));
                pos += 2;
                operands.Add(BinaryPrimitives.ReadUInt16LittleEndian(data[pos..(pos + 2)]));
                pos += 2;
                break;
            case 0x0B: // PLAY_MUSIC music_id
                operands.Add(data[pos++]);
                break;
            case 0x0C: // PLAY_SFX sfx_id
                operands.Add(data[pos++]);
                break;
            case 0x0D: // DIALOG text_id
                operands.Add(BinaryPrimitives.ReadUInt16LittleEndian(data[pos..(pos + 2)]));
                pos += 2;
                break;
            case 0x0E: // TRANSFER (scene change)
                operands.Add(BinaryPrimitives.ReadUInt16LittleEndian(data[pos..(pos + 2)]));
                pos += 2;
                break;
            case 0x0F: // WAIT frames
                operands.Add(data[pos++]);
                break;
            case 0x10: // SET_FLAG flag_id, value
                operands.Add(data[pos++]);
                operands.Add(data[pos++]);
                break;
            case 0x11: // CHECK_FLAG flag_id
                operands.Add(data[pos++]);
                break;
            case 0x12: // MOVE_SPRITE sprite_id, dx, dy
                operands.Add(data[pos++]);
                operands.Add(data[pos++]);
                operands.Add(data[pos++]);
                break;
            case 0x13: // ANIMATE sprite_id, animation_id
                operands.Add(data[pos++]);
                operands.Add(data[pos++]);
                break;
            case 0x14: // COLLISION_CHECK
                break;
            case 0x15: // LOAD_MAP map_id
                operands.Add(data[pos++]);
                break;
            default:
                // Unknown command - skip
                break;
        }

        return new ScriptCommand(commandId, operands);
    }

    /// <summary>
    /// Executes the script commands.
    /// </summary>
    public ScriptExecutionResult Execute(Action<ScriptCommand>? commandHandler = null)
    {
        int pc = 0;
        var result = new ScriptExecutionResult();

        while (pc < Commands.Count)
        {
            ScriptCommand cmd = Commands[pc];
            commandHandler?.Invoke(cmd);

            switch (cmd.Id)
            {
                case 0x04: // JZ
                    if (result.LastCompareResult == 0)
                        pc = (int)(ushort)cmd.Operands[0];
                    else
                        pc++;
                    break;
                case 0x05: // JNZ
                    if (result.LastCompareResult != 0)
                        pc = (int)(ushort)cmd.Operands[0];
                    else
                        pc++;
                    break;
                case 0x07: // RETURN
                    result.ReturnValue = true;
                    return result;
                case 0x0E: // TRANSFER
                    result.TransferScene = (ushort)cmd.Operands[0];
                    return result;
                default:
                    pc++;
                    break;
            }
        }

        return result;
    }
}

/// <summary>
/// A single script command with operands.
/// </summary>
public sealed class ScriptCommand
{
    public byte Id { get; }
    public List<object> Operands { get; } = new();
    public string Name { get; } = string.Empty;

    [Obsolete("Use constructor with name")]
    public ScriptCommand() { }

    public ScriptCommand(byte id, List<object>? operands = null)
    {
        Id = id;
        Operands = operands ?? new List<object>();

        // Map command ID to name
        Name = id switch
        {
            0x00 => "NOP",
            0x01 => "SET",
            0x02 => "SET_VAR",
            0x03 => "CMP",
            0x04 => "JZ",
            0x05 => "JNZ",
            0x06 => "CALL",
            0x07 => "RETURN",
            0x08 => "SHOW_SPRITE",
            0x09 => "HIDE_SPRITE",
            0x0A => "SET_SCROLL",
            0x0B => "PLAY_MUSIC",
            0x0C => "PLAY_SFX",
            0x0D => "DIALOG",
            0x0E => "TRANSFER",
            0x0F => "WAIT",
            0x10 => "SET_FLAG",
            0x11 => "CHECK_FLAG",
            0x12 => "MOVE_SPRITE",
            0x13 => "ANIMATE",
            0x14 => "COLLISION_CHECK",
            0x15 => "LOAD_MAP",
            _ => $"CMD_{id:X2}"
        };
    }

    public T GetOperand<T>(int index)
    {
        if (index >= Operands.Count)
            throw new IndexOutOfRangeException($"Operand index {index} out of range");

        return (T)Convert.ChangeType(Operands[index], typeof(T));
    }

    public override string ToString() => $"{Name}({string.Join(", ", Operands)})";
}

/// <summary>
/// Result of script execution.
/// </summary>
public sealed class ScriptExecutionResult
{
    public bool ReturnValue { get; set; }
    public ushort TransferScene { get; set; }
    public int LastCompareResult { get; set; }
    public Dictionary<string, object> Variables { get; } = new();
}

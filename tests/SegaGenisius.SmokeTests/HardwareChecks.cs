using System.Buffers.Binary;
using SegaGenisius.Core.CPU;
using SegaGenisius.Core.IO;
using SegaGenisius.Core.Memory;
using SegaGenisius.Core.PSG;
using SegaGenisius.Core.VDP;
using SegaGenisius.Core.Z80;
using static SmokeAssert;

internal static class HardwareChecks
{
    public static void CheckCpu()
    {
        var rom = new byte[0x300];
        BinaryPrimitives.WriteUInt32BigEndian(rom, 0xFFFF00);
        BinaryPrimitives.WriteUInt32BigEndian(rom.AsSpan(4), 0x200);
        BinaryPrimitives.WriteUInt32BigEndian(rom.AsSpan(30 * 4), 0x280);
        // MOVEQ, ADDQ, DBF, BSR, STOP.
        WriteProgram(rom, 0x200, 0x7000, 0x7202, 0x5280, 0x51C9, 0xFFFC, 0x6106,
            0x4E72, 0x2000, 0x60FA, 0x5280, 0x4E75);
        WriteProgram(rom, 0x280, 0x5480, 0x4E73);
        var memory = new MemoryManager();
        memory.LoadRom(rom);
        using var cpu = new Cpu68000(memory);
        cpu.Start(200);
        Equal(4u, cpu.Registers.D0, "Loop and subroutine arithmetic");
        Equal(0xFFFFu, cpu.Registers.D1, "DBF low word");
        Equal(true, cpu.Stopped, "STOP state");
        Equal(0x2000, (int)cpu.Registers.SR, "STOP loads status");
        cpu.RequestInterrupt(6);
        cpu.RunToCycle(400);
        Equal(6u, cpu.Registers.D0, "Interrupt wakes STOP");
        Equal(0xFFFF00u, cpu.Registers.A7, "RTE restores the stack");
        Equal(true, cpu.Stopped, "Execution resumes after the interrupted STOP");

        cpu.Reset();
        Equal(0x200u, cpu.Registers.PC, "Reset vector");
        Equal((ushort)0x2700, cpu.Registers.SR, "Reset status");
    }

    public static void CheckVideoAndMemory()
    {
        var memory = new MemoryManager();
        var vdp = new VdpController();
        memory.SetVdp(vdp);
        memory.LoadRom([0x12, 0x34, 0x56, 0x78]);
        Equal(0x12345678u, memory.ReadLong(0), "Cartridge byte order");
        memory.WriteWord(0, 0xFFFF);
        Equal((ushort)0x1234, memory.ReadWord(0), "Cartridge writes ignored");
        memory.WriteLong(0xFF0100, 0x87654321);
        Equal(0x87654321u, memory.ReadLong(0x10E00100), "24-bit address and RAM mirror");

        memory.WriteWord(0xC00004, 0x8154); // Enable display and DMA.
        memory.WriteWord(0xC00004, 0x8F02); // Increment by 2.
        memory.WriteLong(0xC00004, 0xC0000000); // CRAM write.
        memory.WriteWord(0xC00000, 0x000E);
        memory.WriteLong(0xC00004, 0x00000020); // CRAM read.
        Equal((ushort)0x000E, memory.ReadWord(0xC00000), "CRAM data port");
        vdp.RenderFrame(256, 224);
        Equal((byte)255, vdp.FrameBuffer[0], "CRAM red pixel");
        Equal((byte)0, vdp.FrameBuffer[2], "CRAM blue pixel");

        memory.WriteWord(0xC00004, 0x9302); // Two DMA words from cartridge address zero.
        memory.WriteLong(0xC00004, 0x40000080);
        Equal((ushort)0x1234, vdp.ReadWord(0), "DMA first word");
        Equal((ushort)0x5678, vdp.ReadWord(2), "DMA increments destination");

        vdp.BeginScanline(0);
        vdp.EndScanline();
        memory.WriteWord(0xC00004, 0x8C80); // Switch from 256 to 320 pixels mid-frame.
        vdp.BeginScanline(1);
        vdp.EndScanline();
        Equal(256, vdp.FrameWidth, "Frame stride stays constant across a mode change");
        Equal((byte)255, vdp.FrameBuffer[256 * 4], "Second scanline uses the latched stride");
        vdp.BeginScanline(0);
        Equal(320, vdp.FrameWidth, "New frame takes the new width");
    }

    public static void CheckController()
    {
        var memory = new MemoryManager();
        var io = new IoController();
        memory.SetIo(io);
        io.SetJoystick(0, 1 | 16 | 128);
        memory.WriteByte(0xA10009, 0x40);
        memory.WriteByte(0xA10003, 0x40);
        Equal((byte)0x6E, memory.ReadByte(0xA10003), "TH high reads Up and B");
        memory.WriteByte(0xA10003, 0);
        Equal((byte)0x12, memory.ReadByte(0xA10003), "TH low reads Up and Start");
        io.SetJoystick(0, 1 << 6);
        Equal((byte)0x23, memory.ReadByte(0xA10003), "Pressed A is visible with TH low");
        memory.WriteByte(0xA10003, 0x40);
        Equal((byte)0x7F, memory.ReadByte(0xA10003), "Pressed A does not read as B or C");
        Equal((byte)0x7F, memory.ReadByte(0xA10005), "Second controller is independent");
    }

    public static void CheckSound()
    {
        var z80 = new Z80Processor();
        byte[] program = [0x3E, 0xA5, 0x32, 0x00, 0x20, 0x76];
        for (uint i = 0; i < program.Length; i++)
            z80.WriteByte(i, program[i]);
        for (int i = 0; i < 3; i++)
            z80.ExecuteCycle();
        Equal((byte)0xA5, z80.ReadByte(0x2000), "Z80 ROM-to-RAM transfer");
        Equal(true, z80.IsHalted, "Z80 HALT");

        var sound = new PsgController();
        var samples = new short[200];
        sound.GenerateAudio(samples, 0, samples.Length);
        Equal(true, samples.All(s => s == 0), "Reset audio is silent");
        sound.WriteAddressPort(1, 0xB6); // Second bank, channel six.
        sound.WriteDataPort(1, 0xC0);
        sound.WriteAddressPort(0x2B);
        sound.WriteDataPort(0x80);
        sound.WriteAddressPort(0x2A);
        sound.WriteDataPort(0xFF);
        sound.GenerateAudio(samples, 0, samples.Length);
        Equal(true, samples.All(s => s > 0), "YM2612 DAC reaches the mixer");
        sound.Reset();
        sound.WritePsg(0x88);
        sound.WritePsg(0x0C);
        sound.WritePsg(0x90);
        sound.GenerateAudio(samples, 0, samples.Length);
        Equal(true, samples.Any(s => s < 0) && samples.Any(s => s > 0), "PSG square wave");
    }

    private static void WriteProgram(byte[] bytes, int offset, params ushort[] words)
    {
        foreach (ushort word in words)
        {
            BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(offset), word);
            offset += 2;
        }
    }
}

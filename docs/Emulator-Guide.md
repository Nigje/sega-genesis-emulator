# Sega Genisius Emulator guide

## Play a Sample Game

From the project directory on Windows, run this command with the .NET 11 SDK installed.

```powershell
dotnet run --project src/SegaGenisius.Emulator -c Release -- "sample.zip"
```

Click the game window if it lacks focus. Press **Enter** at the title screen, then use the **arrow keys** to move and **Space** to jump. Holding Space sends the A button for as long as the key is held. A quick tap also reaches the game because Windows key-down events are retained until the emulator reads them.

| Keyboard | Genesis input or emulator action |
| --- | --- |
| Arrow keys | Directional pad |
| Space or Z | A, which jumps in Sonic |
| X | B |
| C | C |
| Enter | Start |
| R | Reset the emulated hardware and restart the cartridge |
| F1 | Print 68000 registers in the terminal |
| Esc or Q | Quit |

Other cartridges may assign a different action to the Genesis A button. Sonic starts an automatic demo if you leave the title screen idle.

## How a cartridge becomes a game

1. **Load the cartridge.** [Program.cs](../src/SegaGenisius.Emulator/Program.cs) reads the launch options through [CommandLineOptions.cs](../src/SegaGenisius.Emulator/CommandLineOptions.cs) and starts the session. [CartridgeImage.cs](../src/SegaGenisius.Emulator/CartridgeImage.cs) reads the raw ROM or the single supported ROM entry in a ZIP, checks the size and initial 68000 program counter, and reads the title and video region from the cartridge header.
2. **Boot the CPU.** [Cpu68000.cs](../src/SegaGenisius.Core/CPU/Cpu68000.cs) reads the initial stack pointer and program counter from the cartridge's reset vectors. It interprets instructions and sends reads and writes to [MemoryManager.cs](../src/SegaGenisius.Core/Memory/MemoryManager.cs). The bus routes those accesses to the cartridge, work RAM, controllers, video ports, or sound hardware.
3. **Run one scanline at a time.** [EmulatorMachine.cs](../src/SegaGenisius.Emulator/EmulatorMachine.cs) connects the emulated devices and divides the console's master clock between the 68000 and the [Z80](../src/SegaGenisius.Core/Z80/Z80Processor.cs). It carries fractional clock and audio-sample counts across scanlines and frames. At the end of the visible picture, the video chip enters vertical blanking. Its interrupt can wake or redirect the 68000 so the game can prepare the next frame.
4. **Build the picture.** [VdpController.cs](../src/SegaGenisius.Core/VDP/VdpController.cs) receives tile graphics, palettes, sprites, and scroll settings through the emulated video ports. It composes each visible scanline into an RGBA frame and keeps the output dimensions consistent until the next frame begins. [GameWindow.cs](../src/SegaGenisius.Emulator/Windows/GameWindow.cs) retains the newest frame and draws it when Windows asks the window to repaint, including after a resize or restore.
5. **Generate sound.** [PsgController.cs](../src/SegaGenisius.Core/PSG/PsgController.cs) mixes YM2612 FM and DAC output with SN76489 tones and noise. The Windows host queues the resulting 44.1 kHz mono samples for playback. The sound chip models are approximate.
6. **Return controller input.** At the start of each frame, the window combines fresh key presses and held keys into the first controller's button state. [IoController.cs](../src/SegaGenisius.Core/IO/IoController.cs) exposes those buttons to the game through the emulated three-button port. The game reads the A button and decides whether Sonic can jump.

Supported battery-backed RAM is loaded from a `.srm` file beside the cartridge. Changed save data is written on a normal exit. The `GenisiusEngine` project provides cartridge metadata and standalone asset readers. During play, the game code running on the emulated CPUs controls the graphics and sound.

## Find your way through the core code

- Start with [Cpu68000.cs](../src/SegaGenisius.Core/CPU/Cpu68000.cs) for the execution loop, reset, interrupts, and exceptions. Follow [Instructions](../src/SegaGenisius.Core/CPU/Cpu68000.Instructions.cs) for opcode dispatch and control flow, [Addressing](../src/SegaGenisius.Core/CPU/Cpu68000.Addressing.cs) for operand resolution and bus access, and [Arithmetic](../src/SegaGenisius.Core/CPU/Cpu68000.Arithmetic.cs) for arithmetic, shifts, and flag updates.
- Start with [VdpController.cs](../src/SegaGenisius.Core/VDP/VdpController.cs) for scanline timing and interrupts. [Ports](../src/SegaGenisius.Core/VDP/VdpController.Ports.cs) handles the CPU-facing command words, memory access, and DMA. [Rendering](../src/SegaGenisius.Core/VDP/VdpController.Rendering.cs) turns tile and sprite data into a frame.
- [MemoryManager.cs](../src/SegaGenisius.Core/Memory/MemoryManager.cs) routes 68000 reads and writes. The [cartridge code](../src/SegaGenisius.Core/Memory/MemoryManager.Cartridge.cs) maps ROM and save RAM. The [sound bus](../src/SegaGenisius.Core/Memory/MemoryManager.SoundBus.cs) connects the Z80 and sound chips.
- [Z80Processor.cs](../src/SegaGenisius.Core/Z80/Z80Processor.cs) holds execution state and interrupts. [Instructions](../src/SegaGenisius.Core/Z80/Z80Processor.Instructions.cs), [Arithmetic](../src/SegaGenisius.Core/Z80/Z80Processor.Arithmetic.cs), and [Prefixes](../src/SegaGenisius.Core/Z80/Z80Processor.Prefixes.cs) contain instruction handling, flag updates, and extended opcodes.
- [PsgController.cs](../src/SegaGenisius.Core/PSG/PsgController.cs) mixes samples from the [YM2612](../src/SegaGenisius.Core/PSG/Ym2612.cs) and [SN76489](../src/SegaGenisius.Core/PSG/Sn76489.cs). Their register state and synthesis logic live with each chip.

## Solution layout

| Project | Responsibility |
| --- | --- |
| `SegaGenisius.Core` | Console hardware and device buses |
| `SegaGenisius.GenisiusEngine` | Cartridge metadata, standalone asset readers, and decompression |
| `SegaGenisius.Emulator` | Command-line options, frame scheduling, session lifecycle, and Windows playback |
| `SegaGenisius.SmokeTests` | Hardware and asset regression checks |

The solution groups the first three projects under **Source** and the smoke checks under **Tests**. [Directory.Build.props](../Directory.Build.props) sets the shared .NET target and compiler defaults. The Windows host files are in the emulator project's `Windows` folder. The asset library can be built independently of the hardware core.

## Run without a game window

```powershell
dotnet run --project src/SegaGenisius.Emulator -c Release -- "sample.zip" --frames 2400 --screenshot output.bmp
```

- `--frames N` stops after N frames and runs headlessly by default. Add `--window` on Windows to see and control a bounded run.
- `--screenshot FILE.bmp` stores the last framebuffer as a bitmap. Use a separate output path from the ROM or save file.
- `--trace` prints additional guest CPU exceptions. For a useful report, include the ROM name, command, and first exception or final register dump.
- With no ROM argument, the app boots a small built-in program for 30 frames. Add `--window` on Windows to see the built-in program's output.

## Troubleshooting

| Symptom | What to check |
| --- | --- |
| Music plays but no picture appears | Close any older emulator instance and rerun the build-and-play command. Omit `--no-build` so the window visibility fix is compiled. |
| Space does nothing | Focus the game window. If Sonic is in attract mode, return to the title screen and press Enter to start a game. Try Z, which sends the same A button. |
| The build reports an unsupported target framework | Run `dotnet --version` from the project directory. Install the .NET 11 SDK if only an older SDK is selected. |
| The ZIP is rejected | Check that it contains exactly one supported ROM and that the cartridge fits in 4 MiB. The repository's `test_rom.bin` has an invalid reset vector for booting. |
| A game behaves differently from original hardware | CPU timing, VDP timing and modes, and audio synthesis are approximate. Sonic and the repository smoke checks are the current verification targets. |

## Run the regression checks

```powershell
dotnet build SegaGenisius.sln -c Release
dotnet run --project tests/SegaGenisius.SmokeTests -c Release --no-build
```

The checks cover CPU reset and interrupts, cartridge and RAM access, video ports and frame dimensions, controller reads, sound output, and bitmap round trips.




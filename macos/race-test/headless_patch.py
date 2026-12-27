# headless_patch.py <workspace>: TEST COPIES ONLY (a work folder of setup.ps1 or the Mac's), never the launcher's own workspace. With LCL_TEST=1 in its environment the program takes
# --headless without a boot race: no window, no sound, no dialogs, the pack drives itself. Pictures without a window: LCL_SHOT=<file>; when <file>.want exists its text is the path of
# a .bmp the next frame is written to. LCL_KEYS="10:A 14:A 22:U" presses these at these seconds on the first GameCube controller (A B X Y S, U D L R on the D-pad): a genuine pack without an autopilot. LCL_KEYFILE=<file>: as soon as the file is there its keys are pressed ("A", or "A 20" = held for 20 s) and it is removed: a genuine pack driven by hand (write it elsewhere, then rename it). On a Mac also SDL_MAC_BACKGROUND_APP=1 (no Dock icon).
import os, sys
ws = sys.argv[1]
def edit(f, pairs):
    f = os.path.join(ws, *f.split('/')); t = open(f, encoding='utf-8', newline='').read(); nl = '\r\n' if '\r\n' in t else '\n'; t = t.replace('\r\n', '\n')
    if 'LCL_' in t: print('already done:', f); return
    for a, b in pairs:
        if t.count(a) != 1: sys.exit('%s: %d times: %s' % (f, t.count(a), a))
        t = t.replace(a, b)
    open(f, 'w', encoding='utf-8', newline='').write(t.replace('\n', nl)); print('patched', f)
edit('runtime/src/main.cpp', [('if (g_headless && !BootRace::Requested()) {', 'if (g_headless && !BootRace::Requested() && !std::getenv("LCL_TEST")) {')])
edit('aurora-main/lib/aurora.cpp', [
('      const wgpu::CommandBufferDescriptor cmdBufDescriptor{.label = "Redraw command buffer"};\n', '''      std::string lclPath;
      wgpu::Buffer lclBuffer;
      const uint32_t lclW = presentSource.texture ? presentSource.texture.GetWidth() : 0, lclH = lclW ? presentSource.texture.GetHeight() : 0, lclStride = (lclW * 4 + 255) & ~255u;
      if (static const char* lclShot = std::getenv("LCL_SHOT"); lclShot && finalPresent && lclW) {
        const std::string want = std::string(lclShot) + ".want";
        if (std::ifstream in(want); in) { std::getline(in, lclPath); in.close(); std::remove(want.c_str()); }
        if (!lclPath.empty()) {
          const wgpu::BufferDescriptor d{.label = "LCL shot", .usage = wgpu::BufferUsage::MapRead | wgpu::BufferUsage::CopyDst, .size = uint64_t(lclStride) * lclH};
          lclBuffer = g_device.CreateBuffer(&d);
          const wgpu::TexelCopyTextureInfo from{.texture = presentSource.texture};
          const wgpu::TexelCopyBufferInfo to{.layout = {.bytesPerRow = lclStride, .rowsPerImage = lclH}, .buffer = lclBuffer};
          const wgpu::Extent3D all{lclW, lclH, 1};
          encoder.CopyTextureToBuffer(&from, &to, &all);
        }
      }
      const wgpu::CommandBufferDescriptor cmdBufDescriptor{.label = "Redraw command buffer"};
'''),
('''        ZoneScopedN("Queue Submit");
        g_queue.Submit(1, &buffer);
      }

      if (g_metalfxPendingOutput) {''', '''        ZoneScopedN("Queue Submit");
        g_queue.Submit(1, &buffer);
      }
      if (lclBuffer) {
        const auto format = presentSource.texture.GetFormat();
        const bool bgra = format == wgpu::TextureFormat::BGRA8Unorm || format == wgpu::TextureFormat::BGRA8UnormSrgb;
        lclBuffer.MapAsync(wgpu::MapMode::Read, 0, uint64_t(lclStride) * lclH, wgpu::CallbackMode::AllowSpontaneous,
          [=](wgpu::MapAsyncStatus status, wgpu::StringView) {
            if (status != wgpu::MapAsyncStatus::Success) return;
            const auto* data = static_cast<const uint8_t*>(lclBuffer.GetConstMappedRange(0, uint64_t(lclStride) * lclH));
            std::vector<uint8_t> out(54 + size_t(lclW) * lclH * 4);
            const auto put = [&](size_t at, uint32_t v) { for (int i = 0; i < 4; ++i) out[at + i] = uint8_t(v >> (8 * i)); };
            out[0] = 'B'; out[1] = 'M'; put(2, uint32_t(out.size())); put(10, 54); put(14, 40); put(18, lclW); put(22, lclH); out[26] = 1; out[28] = 32;
            for (uint32_t y = 0; y < lclH; ++y) for (uint32_t x = 0; x < lclW; ++x) {
              const uint8_t* p = data + size_t(lclH - 1 - y) * lclStride + x * 4; uint8_t* q = &out[54 + (size_t(y) * lclW + x) * 4];
              q[0] = p[bgra ? 0 : 2]; q[1] = p[1]; q[2] = p[bgra ? 2 : 0]; q[3] = 255;
            }
            lclBuffer.Unmap();
            const std::string part = lclPath + ".part";
            { std::ofstream f(part, std::ios::binary); f.write(reinterpret_cast<const char*>(out.data()), std::streamsize(out.size())); }
            std::rename(part.c_str(), lclPath.c_str());
          });
      }

      if (g_metalfxPendingOutput) {'''),
])
edit('runtime/src/hle/input/pad.cpp', [
('    MotionTrick::Apply(statuses);\n', '''    MotionTrick::Apply(statuses);
    static const auto lclButton = [](char key) -> uint16_t {
        return key == 'A' ? 0x100 : key == 'B' ? 0x200 : key == 'X' ? 0x400 : key == 'Y' ? 0x800 : key == 'S' ? 0x1000 : key == 'U' ? 8 : key == 'D' ? 4 : key == 'L' ? 1 : key == 'R' ? 2 : 0;
    };
    static const auto lclStart = std::chrono::steady_clock::now();
    const double lclNow = std::chrono::duration<double>(std::chrono::steady_clock::now() - lclStart).count();
    if (static const char* lclKeys = std::getenv("LCL_KEYS"); lclKeys) {
        statuses[0].err = 0;
        for (const char* p = lclKeys; *p;) {
            char* end = nullptr;
            const double at = std::strtod(p, &end);
            if (end == p || *end != ':') break;
            if (lclNow >= at && lclNow < at + 0.13) statuses[0].button |= lclButton(end[1]);
            p = end + 2;
            while (*p == ' ') ++p;
        }
    }
    if (static const char* lclKeyFile = std::getenv("LCL_KEYFILE"); lclKeyFile) {
        static uint16_t lclHeld = 0;
        static double lclUntil = 0;
        if (std::FILE* f = std::fopen(lclKeyFile, "r"); f) {
            char keys[16] = {};
            double seconds = 0.13;
            if (std::fscanf(f, "%15s %lf", keys, &seconds) >= 1) {
                lclHeld = 0;
                for (const char* k = keys; *k; ++k) lclHeld |= lclButton(*k);
                lclUntil = lclNow + seconds;
            }
            std::fclose(f);
            std::remove(lclKeyFile);
        }
        statuses[0].err = 0;
        if (lclNow < lclUntil) statuses[0].button |= lclHeld;
    }
''')])
f = os.path.join(ws, 'runtime', 'src', 'hle', 'input', 'pad.cpp'); t = open(f, encoding='utf-8', newline='').read()
if '#include <chrono> // LCL_' not in t: open(f, 'w', encoding='utf-8', newline='').write('#include <chrono> // LCL_\n#include <cstdio>\n#include <cstdlib>\n' + t)
f = os.path.join(ws, 'aurora-main', 'lib', 'aurora.cpp'); t = open(f, encoding='utf-8', newline='').read()
if '#include <fstream> // LCL_' not in t: open(f, 'w', encoding='utf-8', newline='').write('#include <cstdio>\n#include <cstdlib>\n#include <fstream> // LCL_\n#include <string>\n#include <vector>\n' + t)

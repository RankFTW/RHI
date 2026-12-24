## RHI now supports NR Nexus 2.0

Coming in the next RHI beta (v2.9.7.2 Beta 6). RHI is a free app that installs NR Nexus into your games and keeps it up to date.

**New in the NR Nexus settings (⚙)**
- **Dynamic multiplier** for NVIDIA Streamline output, with its own maximum and target frame rate. Your graphics card and driver need to support it.
- **Simpler setup:** pick the frame generation algorithm first (XeSS-FG, DLSS-G, NVIDIA VFG or AMD FSR FG), then how the frames are shown.
- **Higher multipliers:** NVIDIA VFG up to **8x** with Nexus output, and XeSS-FG up to **6x** with Intel SDK or Nexus output.

**Choose where NR runs**
- RHI now installs the NR Nexus ReShade effect too. Drag **NR Nexus (Drag to Set NR Position)** to where you want it in ReShade's effect list, then tick it. Leave it unticked for the default order.
- If a game has its own `reshade-shaders` folder that RHI didn't make, RHI leaves that folder alone and doesn't add the effect.

**Fixed**
- XeSS-FG Tensor Core no longer turns itself back on after you set it to Off in RHI.

**Good to know**
- If you use **Latest**, RHI updates you to 2.0 by itself. If you picked a specific version, it stays on that one.
- The download is about 470 MB.
- The runtime monitor key is now **F10** on new installs. If you installed NR Nexus before 2.0, it's still **F11**.

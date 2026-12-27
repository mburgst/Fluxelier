# Phone remote control

A phone or tablet in the same network can control the show in its browser. Nothing is installed on the phone, and nothing leaves your network.

## Connecting a phone

1. Choose **Phone remote control…** in the application menu (**Fluxelier ▾**) or with **Ctrl+K**.
2. Select the network that the phone uses and press **Start**.
3. Scan the code with the camera of the phone and open the page.

Windows may ask once whether Fluxelier may accept connections. Allow it for private networks. The window can be closed, the remote control stays on until you press **Stop** or close Fluxelier. Up to six phones can be connected.

![Remote control window with the code for the phone](images/remote-window.webp)

## What the phone can do

| Page | Controls |
| --- | --- |
| **Clips** (VJ) | All layers with posters. A tap launches, clips that run while held do so on the phone too. Columns, stop and mute per layer. |
| **Mix** (VJ) | Master, layer opacities, A/B crossfader, tempo with **Tap**, autopilot and **Next** |
| **Cues** (VJ) | Choose, **Prepare** and **Go** |
| **Macros** (VJ) | The macros of the [Perform window](PERFORMANCE_CONTROLS.md) as faders |
| **Feeds** (Presentation) | Play, pause, next slide and a jump to any slide |

**Blackout** and **Stop all** are always visible. The phone shows what is running and what comes next. The launch grid, the edit lock and all other rules apply to it as they do to a click in the matrix. The phone cannot edit the set.

![Clips, mix and feeds on a phone](images/remote-phone.webp)

If the connection is lost, the page says so and connects again by itself. A clip that is held on the phone ends when the connection does.

## Security

Whoever has the link can control the show, so treat it like a key.

- The code contains a random key of 128 bits. It stands behind the `#` of the link, so the browser never sends it over the network.
- Phone and computer prove to each other that they know the key. Every command is signed and numbered, so nobody can forge or repeat one.
- The connection is **not encrypted**. Somebody in the same network can see the names and posters of the clips, but cannot control anything. Use a private network, not the guest network of the bar.
- Every start has a new code. **Keep this code after a restart** lets known phones connect again, for example after an [unattended start](UNATTENDED.md). The key is then stored in your Windows profile in `%LOCALAPPDATA%\VideoMixer\settings.json`.
- **New code** locks out all phones.
- Fluxelier listens only on the network you selected, and only while the remote control is on. The default port is 8765.

## Limits

- The phone shows posters and states, but no live picture.
- If the computer gets another IP address, start the remote control again.
- Some guest networks do not let devices talk to each other. Then the page does not open. Use another network or the hotspot of the phone.

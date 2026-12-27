# LED lamps

LED strips and matrices can show Program as well: the shelf behind the bar takes on the colors of the picture, or a matrix of 32 × 16 lamps becomes a second screen. Fluxelier sends the colors over the network to controllers that understand **DDP** or **Art-Net**, such as boards with the free firmware [WLED](https://kno.wled.ge/).

## Setting up a controller

1. Choose **LED lamps…** under **▾** next to **Open output** and press **Add**.
2. Enter the IP address of the controller and the number of lamps.
3. Choose which part of Program they show, in percent from the top left corner. A shelf might use the full width and a low strip of the picture.
4. Check **Send Program to these lamps**.

The preview at the top shows the lamps with their colors at their places in the picture. The first lamp has an amber ring.

![LED lamps window with a matrix](images/led-lamps.webp)

| Setting | Meaning |
| --- | --- |
| **Protocol** | DDP for WLED and many pixel controllers. Art-Net for lighting nodes, with 170 lamps per universe from **First universe** on. |
| **Lamps across / down** | A strip has one row. A controller can have up to 4,096 lamps, and there can be eight controllers. |
| **First lamp, Cable** | Where the cable begins and how it runs. A WLED matrix that is set up in WLED itself needs **Top left** and **Row by row**. |
| **Color order** | Only for controllers that do not know the order of their lamps |
| **Brightness, Gamma** | 2.2 makes dark colors look like they do on the screen. Use 1 if the controller corrects colors itself. |

Each lamp shows the average of the picture below it, up to 40 times per second. Effects, master fader and blackout apply. A paused picture is repeated, so that controllers do not fall back to their own program. When the output ends or Fluxelier closes, the lamps go out.

The controllers belong to the computer and not to the set. If they were on, they are on again at the next start.

## Limits

- The protocols have no answer. Fluxelier cannot tell whether a controller is there, so look at the lamps.
- The colors come from the Program preview of the main window. While that window is minimized, no new pictures are sent.
- In Presentation mode the lamps show the selected feed.
- There is no direct output over USB or DMX. Use an Art-Net node for DMX.

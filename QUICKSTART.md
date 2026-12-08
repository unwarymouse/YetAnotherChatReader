# Quick Start

The fastest path from "downloaded the app" to "hearing TTS read Twitch
or YouTube chat aloud." If anything in here is unclear, the full
**Readme** has the long explanation for every option.

## 1. Launch the app

1. Unzip **`YetAnotherChatReader-win-x64.zip`** anywhere you like (a
   folder you can write to, not `Program Files`).
2. Run **`YetAnotherChatReader.exe`** inside the unzipped folder.
   Nothing else needs installing; the app carries its own .NET runtime.
   (If Windows reports a missing `VCRUNTIME140.dll` or `MSVCP140.dll`,
   install the Microsoft Visual C++ 2015-2022 Redistributable (x64).)

Windows may warn that the app is from an unknown publisher the first
time. Click **More info → Run anyway**.

Your settings, voices, sound bites and music all live in that folder,
so you can move or back up the whole folder at once.

Building from source instead? See *Building from source* in the Readme.

## 2. Pick a voice

The app can use three kinds of voice. At first the **Main Voice**
dropdown on the **TTS** tab lists your Windows (SAPI5) voices and
starts on *Microsoft Zira Desktop* (or the first voice there, if Zira
is not installed). Tick Edge in **Settings → TTS** to add those too:

- **SAPI5** — your built-in Windows voices. Nothing to install.
- **Piper** — local neural voices. None ship with the app: download
  a voice from
  [rhasspy/piper-voices](https://huggingface.co/rhasspy/piper-voices)
  (both the `.onnx` file and its `.onnx.json`, e.g.
  `en_US-lessac-medium.onnx` + `en_US-lessac-medium.onnx.json`) and
  put the pair in the `voices` folder; it appears by itself. Hear
  samples on the
  [Piper voice samples page](https://rhasspy.github.io/piper-samples/).
- **Edge** — Microsoft's online neural voices. Nothing to install, but
  they need internet and the text is sent to Microsoft. Only your
  language is listed at first; pick another with the **Edge
  language** dropdown in **Settings → TTS**.

Any kind can be shown or hidden in **Settings → TTS**.

Pick a voice, type something into the text area, and click **Test**.
You should hear it. The **Volume** slider goes up to 200% for quiet
voices.

## 3. Read chat aloud

1. Switch to the **Chat** tab.
2. Only Twitch is shown at first. Click **Connections** to add
   YouTube, or to remove Twitch if you don't use it.
3. **Twitch:** type a channel name (no `#` needed) and click
   **Connect**. **YouTube:** type the channel's handle (`@name`) and
   click **Connect**; if the channel is not live yet the app waits
   for it. Neither needs a login, and both can be connected at once.
4. Tick **Enable TTS for chat** to start reading messages.
5. Optional: tick **Auto reconnect** so the app rejoins by itself if
   the connection drops, and when you restart it.

Right-click any chatter or word in the chat log for quick actions
(mute, custom voice, custom spoken name, blocked word, replacement).
**Skip** cuts off the message being read.

## 4. Sound bites and music

No sound bites or music ship with the app: bring your own audio.
Sound bites are switched on, with a 30-second cooldown per chatter,
so they work as soon as you add some.

Drop `.wav`, `.flac`, `.ogg` or `.mp3` files into the `soundbites`
folder, then **Add** them in **Chat Settings → Soundbites** with a
name, like `laugh`. Chatters then type `*laugh*` inside a message, or
`!laugh` on its own. Several files under one name form a pool: one of
them is picked at random each time. **Allow chat soundbites** there
turns them off.

Music works the same way: drop files into the `music` folder and name
them in **Chat Settings → Music**, like `chill`; chatters start it
with `*music:chill*` and it plays quietly under the speech.

The release also starts with a 5-second reading delay (so moderators
can delete a message first), skips each chatter's very first message
(a common spam-bot guard), and tidies up chat text before reading it.
All of this is in **Chat Settings**.

## 5. Save your setup

Settings are written to `settings.json` as you change them, so there
is nothing to remember. **File → Export settings** makes a copy you
can keep or move to another machine.

You're done with the basics. Open **Help → Readme** for the full
feature walkthrough — filters, custom voices, `!setvoice`, intro
stingers, the skip hotkey, troubleshooting. **Help → Inline Tags
reference** covers the inline-tag system (chatters typing `*fart*`,
`*voice:bob*`, `*radio,echo*`, etc.) in detail.

## What if something goes wrong?

- **A Piper voice is listed but silent** — `espeak-ng.dll` and the
  `espeak-ng-data` folder must sit beside the exe. Unzip the release
  again, keeping the whole folder together.
- **An Edge voice is silent** — it needs an internet connection.
- **No sound at all** — check the **Audio Devices** dropdown on the
  TTS tab. The app routes everything through whichever output is
  selected there.
- **The YouTube row is missing** — click **Connections** on the Chat
  tab and add it.
- **Anything else** — look at the **Log** tab inside the app for an
  error message.

For more: **Help → Readme** has a full Troubleshooting section.

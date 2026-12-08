# Inline Tags & Soundbites — Tutorial + Reference

A complete guide to the inline emotive tag system: the markup chatters
type in regular Twitch chat to play soundbites, change voices, pause
the reader, apply DSP effects, pan stereo, and combine all of those
in one expression. Covers both the chatter-typed syntax and the
streamer-side configuration that makes it work.

> **TL;DR for chatters:** wrap a directive in single asterisks anywhere
> in your message. `*fart*` plays a sound. `*voice:bob* hi` switches
> voice. `*slow,voice:bob* spooky news *voice:main* normal again`
> combines them. `**bold**` and `***triple***` chat emphasis still
> works — only single-asterisk wraps fire.

---

## Contents

- [Quick start](#quick-start)
- [Why inline tags?](#why-inline-tags)
- [Tag reference](#tag-reference)
  - [Soundbites — `*name*`](#1-soundbites--name)
  - [Pause — `*pause:N*`](#2-pause--pausen)
  - [Voice — `*voice:name*`](#3-voice--voicename)
  - [Speed — `*slow*` / `*fast*`](#4-speed--slow--fast)
  - [Volume — `*volume:N*`](#5-volume--volumen)
  - [Pan — `*pan:X*`](#6-pan--panx)
  - [DSP effects — 30 of them](#7-dsp-effects)
  - [Music — `*music:name*`](#8-music--musicname)
  - [Inline presets — `*preset:name*`](#9-inline-presets--presetname)
  - [Compound tags — `*a,b,c*`](#10-compound-tags--abc)
  - [Closing tags — `*/name*`](#11-closing-tags--name)
- [The cursor model](#the-cursor-model)
- [Soundbite features](#soundbite-features)
  - [Random pools](#random-pools)
  - [Weighted random](#weighted-random)
  - [Aliases](#aliases)
  - [Cooldown](#cooldown)
- [Voice mood inference](#voice-mood-inference)
- [Limits and safety](#limits-and-safety)
- [Examples cookbook](#examples-cookbook)
- [Inline tags in intro stingers](#inline-tags-in-intro-stingers)
- [Streamer-side configuration](#streamer-side-configuration)
- [Testing your inline tag setup](#testing-your-inline-tag-setup)
- [FAQ](#faq)

---

## Quick start

For the streamer:

1. Drop short audio files (`.wav`, `.flac`, `.ogg`, `.mp3`) into the
   `soundbites/` folder next to the `voices/` folder.
2. Open **Chat Settings → Soundbites**.
3. Click **Add**. Map a chatter-typed name like `fart` to one of the
   files like `fart1.mp3`.
4. Tick **Allow chat soundbites** at the top of that tab.
5. Done. Chatters can now type `*fart*` in your channel and the sound
   plays.

For chatters once the streamer has it set up:

```
just typed something *fart* lol
```

…produces TTS for `"just typed something"`, then plays the fart sound,
then TTS for `"lol"`. The asterisks are markup, not spoken text.

---

## Why inline tags?

Pre-tag chat readers have a single style: read every message in one
voice at one speed. Tags let chatters add **inline expression** without
the streamer mediating each one:

- **Comedic timing** — pause for effect (`*pause:1.5*`), play a punchy
  sound (`*airhorn*`), or chain both (`*pause:0.3,airhorn*`).
- **Roleplay / dialogue** — switch voices mid-sentence. Multiple
  characters in a single chat line.
- **Mood / atmosphere** — apply DSP effects (`*radio*`, `*cave*`,
  `*megaphone*`) for a specific message or the whole rest of the line.
- **Spatial placement** — `*pan:left*` puts a voice in one ear so two
  voices can have a dialogue with stereo separation.

The system is **opt-in per channel** (off by default). Streamers
control which sounds exist, set per-user cooldowns, and can curate a
voice pool that restricts which voices chatters can pick.

---

## Tag reference

Every tag is wrapped in **single asterisks**: `*name*`. The parser
explicitly excludes `**bold**` and `***triple***` so existing chat
emphasis conventions survive.

### 1. Soundbites — `*name*`

Plays the configured soundbite (or its alias). Always at default
speed/volume/pan, no DSP — bare `*name*` doesn't pick up the cursor
state. Use the [compound form](#10-compound-tags--abc) to attach
modifiers.

```
chatter: i love beans *fart*
plays:   "i love beans" then the fart soundbite
```

If multiple entries share the name, one is picked at random per
trigger (see [Random pools](#random-pools)). If the name
doesn't exist, the tag silently drops — surrounding text still
speaks.

### 2. Pause — `*pause:N*`

`N` seconds of silence between TTS phrases. Range: `0.1` to whatever
the streamer set in **Soundbite Control** (default cap 10 s, range
1–30 s). A value above 0 but below `0.1` clamps up to `0.1`; `0` and
negative values are dropped; above the cap clamps down. The cap is
for the whole message: once a message's pauses add up to it, later
pauses are dropped. Non-numeric values silently drop.

```
chatter: wait for it *pause:1.5* boom
plays:   "wait for it" → 1.5 s silence → "boom"
```

Pauses count toward the per-user soundbite cooldown — same as actual
soundbite triggers.

### 3. Voice — `*voice:name*`

Switches the **voice cursor** for the rest of the message. Subsequent
text segments use the new voice until another `*voice:X*` directive
or the message ends.

```
chatter: Alice said *voice:alice* hi *voice:bob* hello back
plays:   "Alice said" (default) → "hi" (alice) → "hello back" (bob)
```

**Name lookup** mirrors `!setvoice`:

- If **setVoice Pool** is non-empty (Chat Settings → setVoice Pool),
  only pool shorthands match. `*voice:dagothur*` resolves through the
  pool to whatever voice the streamer mapped.
- If the pool is empty, free-form lookup over every discovered voice.
  Substring match, case-insensitive — `*voice:morgan freeman*`,
  `*voice:lessac*`, `*voice:jenny*` all hit the right voice.

#### `*voice:main*` — revert to default

`main` is a reserved keyword that resolves to the chatter's per-message
default voice. Reads more naturally mid-sentence than the closing form
`*/voice*`:

```
chatter: I'm normal *voice:bob* but bob's here too *voice:main* anyway
chatter: I'm normal *voice:bob* but bob's here too */voice* anyway
```

Both produce identical results.

If the voice name doesn't resolve, the cursor stays unchanged and a
status-bar warning appears — the rest of the message still plays in
whatever voice was active.

### 4. Speed — `*slow*` / `*fast*`

Bare-name modifiers — change the **speed cursor** for the rest of the
message.

| Tag | Effect |
|---|---|
| `*slow*` | 70% speed (~30% slower) |
| `*fast*` | 130% speed (~30% faster) |
| `*/slow*` or `*/fast*` | Revert to default speed |

```
chatter: wait for it *slow* very dramatic */slow* and back to normal
```

Speed only affects **TTS text**. Bare soundbites always play at 100%.
To play a sound at modified speed, use the [compound form](#10-compound-tags--abc).

### 5. Volume — `*volume:N*`

Per-segment volume. `N` is a percentage clamped to **[0, streamer
cap]**, where the streamer cap defaults to 200% and is configurable
in **Chat Settings → Other → Maximum *volume:N* (%)** (range 1–300).
100 is normal; 0 is silent; 200 is +100% boost (2× synth output);
300 is +200% (the hard ceiling).

```
chatter: SHHH *volume:30* listen carefully */volume*  THIS IS LOUD *volume:180* now louder
```

`*/volume*` reverts to the chatter's per-message default volume.

**Boost behavior above 100%:** the audio buffer is multiplied
linearly. Quiet sources (typical Piper / SAPI5 TTS) boost
cleanly. Already-loud transients (gun-shot soundbites, vowel peaks)
may **hard-clip** at the OS audio layer (WASAPI pins out-of-range
float samples to ±1.0, producing
a harsh square-wave edge). If you hear that, back off to
`*volume:130*` or `*volume:150*`.

### 6. Pan — `*pan:X*`

Stereo pan. Five accepted forms:

| Tag | Effect |
|---|---|
| `*pan:left*` or `*pan:l*` | Full left (-1.0) |
| `*pan:right*` or `*pan:r*` | Full right (+1.0) |
| `*pan:center*` / `*pan:c*` / `*pan:mid*` | Center (0.0) |
| `*pan:0.4*` / `*pan:-0.4*` | Signed numeric in [-1, 1]. Negative = left, positive = right |
| `*pan:left:0.4*` / `*pan:right:0.4*` | Direction + intensity (40% leftward / rightward) |
| `*/pan*` | Revert to center |

```
chatter: speaking from the *pan:left* left side *pan:right* now the right
chatter: subtle bias *pan:left:0.3* toward the left
```

Mono synth output expands to stereo when pan ≠ 0. Constant-power gain
law — perceived loudness stays constant across the pan sweep, no
"hole in the middle" you'd get from a linear law.

> **Note on the comma:** the original syntax sketch was
> `*pan:left, 0.4*`, but commas inside a tag mean "split into a
> compound" (see [Compound tags](#10-compound-tags--abc)). The
> direction+intensity form uses a colon — `*pan:left:0.4*` — to fit
> inside a single tag value.

### 7. DSP effects

30 audio effects. Apply to TTS text as a
cursor or to soundbites via the compound form. Effects can **stack**
in a compound: `*radio,echo*` chains both.

#### Filter / character (timbre)

| Tag | Effect |
|---|---|
| `*radio*` | AM-radio bandpass + soft-clip warmth |
| `*phone*` | POTS-bandwidth bandpass — phone call feel |
| `*muffled*` | Lowpass — through-a-pillow / behind-a-wall |
| `*tinny*` | Highpass — tiny laptop speaker / pocket transistor |
| `*megaphone*` | Midrange bandpass + hard-clip crunch (shouty, not warm) |
| `*old*` | Narrow bandpass + crackle — 1920s phonograph |
| `*whisper*` | Highpass + envelope-modulated breath noise + level cut |
| `*nasal*` | Midrange (1200–2800 Hz) emphasis + softened highs |
| `*walkie*` | Tactical-comms: tight bandpass + heavy compression + squelch clicks |

#### EQ shelves

| Tag | Effect |
|---|---|
| `*bass*` | Low-shelf +6 dB below 200 Hz — adds bottom, keeps body |
| `*treble*` | High-shelf +6 dB above 4 kHz — adds air, keeps body |

#### Distortion

| Tag | Effect |
|---|---|
| `*clip*` | Hard digital clipping at +12 dB — over-amplified wav feel |
| `*overdrive*` | Asymmetric soft-knee saturation — guitar-amp warm distortion |

#### Modulation

| Tag | Effect |
|---|---|
| `*robot*` | Ring modulation with 30 Hz carrier — metallic timbre |
| `*tremolo*` | 5 Hz amplitude modulation — pulsing volume |
| `*vibrato*` | 5 Hz pitch modulation — sister to tremolo |
| `*flanger*` | Slow LFO sweep on a short delay — swooshy comb sweep |
| `*chop*` | 8 Hz square-wave gating — hard on/off chops vs tremolo |
| `*bitcrush*` | 6-bit quantize + 4× decimation — lo-fi digital crunch |
| `*underwater*` | Heavy lowpass + slow wobble — submerged feel |

#### Spatial / time

| Tag | Effect |
|---|---|
| `*cave*` | Chained delay-tap reverb (~0.5 s tail) — grotto |
| `*hall*` | Long reverb tail (~1.9 s) — concert hall |
| `*echo*` | Single 250 ms echo tap with feedback |
| `*slapback*` | Single 80 ms delay, no feedback — 50s rockabilly vocal |
| `*stutter*` | Prepend 3 repeats of the first 100 ms — h-h-h-hello |
| `*reverse*` | Play audio backward |

#### Pitch presets — parameterized via `*pitch:<value>*`

| Tag | Effect |
|---|---|
| `*pitch:high*` | 1.3× sample rate — moderately high |
| `*pitch:low*` | 0.7× sample rate — moderately low |
| `*pitch:chipmunk*` | 1.6× sample rate — extreme up, cartoonish |
| `*pitch:demon*` | 0.55× sample rate — extreme down, growly |

Pitch uses the **sample-rate trick** — speed and pitch shift together
(no separate time-stretch). Faster sample rate → faster + higher;
slower → slower + lower.

#### Closing effects (per-effect close)

When an effect chain like `*radio,echo*` is active, closing tags
target individual effects:

- `*/radio*`, `*/echo*`, `*/cave*`, etc. — close JUST that effect
  from the chain. Other stacked effects keep playing.
- `*/pitch*` — close the pitch effect (covers all four pitch
  values: high, low, chipmunk, demon).
- `*/effect*` — umbrella close. Clears the ENTIRE chain.

```
*radio,echo,hall* a */echo* b */effect* c
↳ "a" plays with [radio, echo, hall]
↳ */echo* removes just echo → chain is [radio, hall]
↳ "b" plays with [radio, hall]
↳ */effect* clears everything → chain is []
↳ "c" plays with no effects
```

Per-effect closes also work in compound form: `*/radio,/echo*`
removes both radio and echo from the chain in one tag pair.

### 8. Music — `*music:name*`

Plays a configured background-music clip underneath subsequent TTS,
soundbites, and pauses. The music is mixed in at the streamer-
configured gain (default 30%, ~-10 dB) so foreground voices stay
intelligible.

```
chatter: *music:calm* *voice:spy* sure hope I don't get seen
plays:   calm music starts → "sure hope I don't get seen" (spy voice, calm underneath)

chatter: *voice:guard* intruder alert! *music:chase* *voice:spy* time to run
plays:   "intruder alert!" (guard) → music swaps from idle to chase →
         "time to run" (spy, chase music underneath)
```

**Music auto-clears at end of message.** Same lifecycle as every
other cursor — chatters can't stack messages with music persisting
between them. Inside one message you can swap clips freely with
additional `*music:other*` tags (hard cut, no crossfade).

`*/music*` stops the music mid-message if the chatter wants silence
before the message ends.

**Configuration**: streamer adds music clips in **Chat Settings →
Music** (name → file in the `music/` folder). Each clip is decoded,
down-mixed to mono, resampled to 24 kHz, and cached on first use —
so repeated triggers of the same music don't re-load from disk. The
**Music gain** slider in the same tab controls how loud all music
sits underneath voices.

**Music plays continuously, even during pauses.** The music bed
runs on its own audio output stream (`MusicMixer`, an
`sd.OutputStream` callback) completely independent of the
foreground TTS / soundbite / pause stream. Item handoffs in the
foreground don't fragment the music — the callback fills audio
frames continuously regardless of what TTS is doing.

**Compound use:** `*music:chase,fart*` switches music AND plays the
fart soundbite (with chase music underneath). `*/music,fart*` stops
the music AND plays the fart (with no music). The music change
applies BEFORE the sound fires so the sound gets the new music
underneath.

**Limits:**
- Music can't outlast a single message (auto-clear at end-of-message)
- One music clip active at a time (a second `*music:X*` replaces the first)
- File length isn't capped — but very long files take a one-time decode hit on first trigger
- Music doesn't carry into intro stingers' chat-message follow-up

#### Music modifiers (`m`-prefix family)

The music side has its own parallel set of modifiers, all distinct
from the foreground tags. They target the currently-playing music
INDEPENDENTLY of the TTS / soundbite stream — so you can pan music
left while voices play centered, slow the music down without
slowing the voices, etc.

| Tag | Effect |
|---|---|
| `*mvolume:N*` | Override the music gain (0.01–2.0; default streamer cap is 1.0, raise via Other tab). Default 0.5 when bare. Wins over the streamer's global gain until music changes or message ends. |
| `*mpan:left*` / `*mpan:right*` / `*mpan:0.4*` / `*mpan:left:0.3*` | Pan the music. Same syntax as `*pan:X*`. Bare `*mpan*` re-centers. |
| `*mspeed:slow*` / `*mspeed:fast*` | 0.7× / 1.3× music playback speed. |
| `*mpitch:high*` / `*mpitch:low*` / `*mpitch:chipmunk*` / `*mpitch:demon*` / `*mpitch:0.85*` | Pitch-shift the music via sample-rate trick (combines multiplicatively with mspeed). Numeric form clamps to 0.1–4.0. |
| `*mdsp:bass*` / `*mdsp:tinny*` / `*mdsp:radio*` etc. | Apply a DSP effect to the music side only. Any of the 30 DSP effects. Bare `*mdsp*` clears the music DSP. |
| `*mpause:N*` | Pause ONLY the music for N seconds; foreground TTS keeps speaking. Music time stops — when the pause expires, music resumes from where it was. Bare `*mpause*` defaults to 1 second. Capped at 60 s. |
| `*mfadeout:N*` | Music starts fading out NOW over N seconds, then stops. Bare `*mfadeout*` defaults to 1 second. Capped at 30 s. |
| `*mfadein:N*` | The NEXT `*music:X*` will fade in over N seconds. Configuration only — doesn't affect already-playing music. Bare `*mfadein*` defaults to 1 second. |

**Combine freely inside the music tag:**

```
*music:chase,mvolume:0.6,mspeed:fast,mdsp:bass,mpitch:high,mfadein:2*
```

…starts the chase clip with: 60% gain, 1.3× faster, bass boost, 1.3×
higher pitch, fading in over 2 seconds. The orchestrator bundles all
modifiers into one music_state item that processes BEFORE the
music_set, so the first sample heard is already shaped.

**Sub-directive cap:** `MAX_SUB_DIRECTIVES_PER_TAG` is 8, so an 8-piece
music compound fits comfortably. Going beyond that truncates with the
existing audible-but-harmless fallback.

**mvolume vs gain:** `*mvolume:N*` overrides the streamer's
**Music gain** slider value (Chat Settings → Music) for the active
clip only. Chatters can dial individual music moments louder or
quieter than the streamer-set default. `*/music*` or end-of-message
resets the override.

**Bare-mid-message use:** music modifiers can also fire on their
own outside a music compound. `*mvolume:0.2*` mid-message dims the
currently-playing music to 20%. `*mspeed:fast*` speeds it up.
`*/music*` stops it. End-of-message resets everything.

### 9. Inline presets — `*preset:name*`

Streamer-configured macros. Each preset maps a short name to a
compound-tag body string. When a chatter types `*preset:hype*` and
the streamer has `hype → voice:announcer,fast,megaphone`, the
orchestrator rewrites the message to
`*voice:announcer,fast,megaphone*` BEFORE parsing. From that point
on, all the normal compound semantics apply.

```
streamer's preset:    hype → voice:announcer,fast,megaphone
chatter:             welcome to *preset:hype* THE MAIN EVENT
plays:               "welcome to" (default) → "THE MAIN EVENT" (announcer voice, fast, megaphone)
```

Configure presets in **Chat Settings → Inline Presets**. Body strings
support every directive: `voice:`, `slow`, `fast`, `volume:N`,
`pan:X`, effects, soundbites, pauses. Examples:

| Preset name | Body |
|---|---|
| `scary` | `voice:demon,cave,slow` |
| `hype` | `voice:announcer,fast,megaphone` |
| `whisper_announce` | `voice:bob,whisper,volume:40` |
| `dramatic_pause` | `pause:1.5,voice:narrator,slow` |
| `rim_shot` | `pause:0.3,airhorn` |

Presets are **single-pass** — a body containing `*preset:other*`
won't expand recursively. A tag naming an unknown preset is
dropped silently, like any other unknown tag.

### 10. Compound tags — `*a,b,c*`

Multiple directives in one tag pair, comma-separated. Up to **8**
sub-directives per compound (`MAX_SUB_DIRECTIVES_PER_TAG`). The
relationship between sub-tags determines semantics — that's why the
parser treats compounds atomically instead of flattening to
independent tags.

| Compound shape | Effect |
|---|---|
| `*slow,voice:X*` | Voice → X **and** speed → slow, **tied** to voice. Voice change → slow auto-clears |
| `*radio,voice:X*` | Voice → X **and** effect → radio, tied. `*/voice*` → radio cleared |
| `*slow,fart*` | Soundbite plays at slow speed. **One-shot** — no cursor changes |
| `*pan:left,fart*` | Soundbite plays panned left. One-shot |
| `*radio,echo*` | Effect chain stacked: radio → echo. Cursor change |
| `*pause:3,voice:X*` | Pause first, then voice cursor → X for subsequent text |
| `*shoots,wait:0.5,bodyfall*` | Pre-mix two soundbites with 0.5s start-to-start spacing — overlapping playback (see below) |
| `*/voice,/slow*` | Both cursors revert (closes can be combined) |

#### `wait:N` — tightly mixed soundbites and trailing TTS

`wait:N` is a compound-only sub-directive that builds a **positional
timeline** for everything that comes after it in the compound (and,
optionally, the immediately-following text segment). Each `wait:N`
advances a cursor; sounds register at the current cursor; a trailing
`wait:N` followed by `voice:X` pulls the next text segment into the
same pre-mixed buffer at the cursor offset — so TTS overlaps the
sound tails instead of playing after them. Without `wait`, separate
`*A* *B*` and trailing TTS each go through their own
`sd.play()/wait()` boundary (5–50 ms of silence each side), which
fragments a fast cue.

```
chatter: *shoots,wait:0.3,bodyfall,wait:0.3,voice:deckard cain* Next time put the cookie down.
plays:   shoots starts at 0.0s
       → bodyfall starts at 0.3s (mixed with shoots' tail)
       → "Next time..." (deckard cain voice) starts at 0.6s
         (mixed with bodyfall's tail)
```

The whole thing lands in **one** `sd.play` call: the two soundbites
are loaded, the trailing TTS is synthesized, all three are mixed
sample-accurately into a single buffer, then played.

##### Walk semantics

The compound's sub-tags are walked left-to-right with a cumulative
offset cursor:

- Each `wait:N` advances the cursor by `N` seconds (clamped 0–30).
- Each soundbite registers at the current cursor.
- `voice:X` updates the voice cursor (no offset advance).
- If the cursor advances **past** the last sound (i.e. there's a
  trailing `wait` before/around `voice:X`), the immediately-
  following text segment becomes a TTS event mixed in at that
  offset using the new voice cursor.

| Form | Timeline |
|---|---|
| `*A,wait:0.5,B*` | A at 0.0s, B at 0.5s — overlap if A is longer than 0.5s |
| `*A,wait:0,B*` | True simultaneous — both at 0.0s (sounds add, may peak loud) |
| `*A,B,wait:0.3,C*` | A at 0, B at 0 (true overlap), C at 0.3 |
| `*A,wait:0.3,wait:0.2,B*` | Waits accumulate: B at 0.5 |
| `*A,wait:0.5,bad,B*` | A missing name is skipped and does not move the cursor — A at 0, B at 0.5 |
| `*A,wait:0.3,voice:Y* hi` | A at 0, "hi" (voice Y) at 0.3 — TTS overlaps |
| `*A,wait:0.3,B,wait:0.3,voice:Y* hi` | A at 0, B at 0.3, "hi" (voice Y) at 0.6 |
| `*wait:0.3,voice:Y* hi` | No sounds, just delayed TTS at 0.3 (voice Y) |
| `*A,B*` | No wait → falls through to two separate enqueued items |

**Range:** 0.0–30.0 seconds (handler ceiling). The streamer can
**lower** this further via **Chat Settings → Other → Maximum
*wait:N* offset** (default 30s). Outside that range clamps. The
ceiling is memory-driven — the entire mix (sounds + trailing TTS +
intervening silence) lives in one buffer at the master sample rate,
so a 30s wait + a 2s TTS allocates ~3 MB at 24 kHz mono. For even
longer delays, use a separate `*pause:N*` between bare tags — that
appends a silence item to the worker queue instead of materializing
the silence as audio samples.

**Compound modifiers:** sound-side modifiers (compound's `volume:N`,
`pan:X`, effect names) apply to the SOUNDS before mixing. The
trailing TTS uses the cursor's modifiers (which include any tied
modifiers from `*radio,voice:X*` etc.) — same as a normal text
segment after the compound would. So
`*shoots,wait:0.3,bodyfall,volume:50,echo,wait:0.3,voice:Y* hi`
mixes shoots+bodyfall at 50% volume with echo, then "hi" at 0.6s
in voice Y at the cursor's volume/effects.

**Trailing TTS only consumes ONE segment**: only the segment
immediately after the compound. If a sound or another compound sits
between the compound and the next text, no trailing TTS overlap
happens — the wait is effectively unused (cursor still updates).

**The two compound semantics in one rule:**

- A modifier (speed/volume/pan/effect) **paired with a voice change**
  becomes **tied** — auto-clears when the voice cursor changes.
- A modifier **paired with a sound or pause** is **one-shot** —
  applies only to that compound's triggers; cursor is unchanged.

Modifiers **alone in a compound** (no voice, no triggers) act like
the bare cursor form: `*radio,echo*` alone sets the effect-chain
cursor, persisting across voice changes.

### 11. Closing tags — `*/name*`

Revert a cursor to the message default. Cursors auto-reset between
messages anyway, but `*/X*` lets you turn an effect off mid-line.

| Close | Reverts |
|---|---|
| `*/voice*` | Voice cursor → default. Also clears tied speed/volume/pan/effects |
| `*/slow*` or `*/fast*` | Speed cursor → default |
| `*/volume*` | Volume cursor → default |
| `*/pan*` | Pan cursor → center |
| `*/<effect>*` (e.g. `*/radio*`, `*/echo*`) | Remove just that one effect from the chain |
| `*/pitch*` | Clear all 4 pitch variants (high/low/chipmunk/demon) from chain |
| `*/effect*` | Umbrella — clears entire effect chain in one tag |
| `*/music*` | Stop background music (auto-also fires at end of message) |

`*/name:value*` (e.g. `*/pitch:high*`) is treated identically to
`*/name*` (e.g. `*/pitch*`) — chatters often mirror the open form
and we accept both.

Closes for unknown names are silent no-ops.

---

## The cursor model

Each chat message starts with **default voice + speed + volume + pan +
no effects**. Inline tags advance per-message **cursors** that affect
subsequent text segments. Closing tags revert. **Cursors auto-reset
between messages** — no state carries from one chat line to the next.

There are **five cursors**:

- `cur_voice` — the active voice
- `cur_speed` — the active speed (slider value 50–200)
- `cur_volume` — the active volume (0.0–3.0; the streamer's Other-tab cap defaults to 2.0)
- `cur_pan` — the active pan (-1.0 to 1.0)
- `cur_effects` — the active effect chain (list of effect names)

Each modifier cursor (everything except voice) has a companion
**tied flag**: `speed_tied_to_voice`, `volume_tied_to_voice`,
`pan_tied_to_voice`, `effect_tied_to_voice`. The flag is set when
the cursor was changed in the same compound that changed the voice
(e.g., `*slow,voice:X*` ties speed to voice X). When True, a
subsequent voice change reverts the tied cursor to its default;
when False (i.e., a bare `*slow*` set it), the cursor persists
across voice changes.

### Bare vs tied — examples

```
*slow* hello *voice:bob* hi
↳ Bare *slow* → speed=70, NOT tied
↳ "hello" plays default voice, slow
↳ Voice change to bob → speed STAYS slow (not tied)
↳ "hi" plays bob, slow
```

```
*slow,voice:alice* hello *voice:bob* hi
↳ Compound *slow,voice:alice* → voice=alice, speed=70, TIED to alice
↳ "hello" plays alice, slow
↳ Voice change to bob → tied speed CLEARS (alice's tie is stale)
↳ "hi" plays bob, default speed
```

### Bare sounds ignore cursors

A bare `*name*` soundbite ALWAYS plays at default speed/volume/pan,
with no effects, regardless of the cursor state. To play a sound
with modifiers, use the compound form:

```
*slow* this is slow *fart*
↳ "this is slow" plays at speed=70 (cursor)
↳ Bare *fart* IGNORES the cursor → plays at speed=100
```

```
*slow* this is slow *slow,fart*
↳ "this is slow" plays at speed=70 (cursor)
↳ Compound *slow,fart* → fart plays at speed=70 (compound-local)
```

This separation prevents accidental "everything is slow" sound spam
when the chatter just wanted slow narration.

### Compound + voice — tying

A voice change in a compound captures any modifiers in the same
compound as **tied** state:

```
*slow,radio,voice:demon* I have terrible news *voice:main* anyway
↳ Compound: voice → demon, speed=70, effect=[radio], all TIED
↳ "I have terrible news" plays demon, slow, radio
↳ Voice change to main → tied speed AND tied effect both clear
↳ "anyway" plays main, default speed, no effect
```

### Compound + triggers — one-shot

A compound containing a sound or pause applies its modifiers ONLY to
those triggers. The cursors stay unchanged:

```
*slow,fart* hello
↳ Compound: speed → 70 ONE-SHOT for the fart only
↳ Fart plays at 70%
↳ "hello" plays at default speed (cursor unchanged)
```

---

## Soundbite features

### Random pools

**Multiple entries with the same name** form a pool. A single trigger
picks one at random:

```
Soundbites:
  fart   →  fart1.mp3
  fart   →  fart2.mp3
  fart   →  fart3.mp3
```

`*fart*` and `!fart` each fire one of the three at random per
trigger. No order tracking — two calls in a row CAN repeat (this is
by design; matches what most users want).

### Weighted random

Each soundbite entry has a **weight** (default 1, range 1–100). When
multiple entries share a name, weight biases the random pick. Set
weights in the **Soundbite Add/Edit dialog**:

```
Soundbites:
  fart  →  fart_normal.mp3      weight=10
  fart  →  fart_normal2.mp3     weight=10
  fart  →  fart_godzilla.mp3    weight=1
```

`*fart*` plays one of the two `fart_normal*` 95% of the time and the
godzilla fart ~5% (1 in 21 — `1/(10+10+1)`). The "shiny pokémon"
pattern.

Weights have no effect when only one entry shares the name.

### Aliases

A second name that redirects to an existing soundbite pool. Single
step (alias → pool, no chains).

```
Soundbites:                   Aliases:
  fart  →  fart1.mp3            farts  →  fart
  fart  →  fart2.mp3            kek    →  laugh
  laugh →  laugh1.mp3
```

`*farts*` resolves through the alias to the `fart` pool. `*kek*`
resolves to `laugh`. Aliases pointing at non-existent pools are
flagged `(missing target)` in the dialog.

### Cooldown

**Per-user cooldown** in seconds, configured in **Chat Settings →
Soundbite Control → Per User Cooldown (sec)**. 0 = disabled
(default). When set, a chatter who triggers any cooldown-eligible
inline action (soundbite OR `*pause:N*`) is throttled until the
cooldown expires.

When a chatter is on cooldown, **all inline tags from that message
strip silently** — the TTS reads just the remaining text. Voice/
speed/volume/pan/effect cursor changes are exempt (they're free —
cursor-only, no audio queued), but they get stripped along with
everything else if the chatter happens to be on cooldown when the
message arrives.

Cooldowns are session-only — restarting the app gives everyone a
clean slate. Toggling the soundbite gate off also wipes pending
cooldowns.

---

## Voice mood inference

Optional auto-prefix that detects message-level emotional cues and
prepends an implicit compound tag. Toggle in **Chat Settings →
Other → Voice mood inference** (off by default).

| Pattern | Triggers prefix |
|---|---|
| ≥ 4 words AND ≥ 80% of multi-character words are uppercase | `*megaphone,fast*` |
| ≥ 2 ellipses (`...`) anywhere in the text | `*whisper,slow*` |

Single-letter words ("I", "A") are excluded from both numerator and
denominator of the casing ratio so "I AM HERE TOO" registers
(3 multi-char caps / 3 multi-char total = 100%) but "I am here too"
doesn't (0/3 = 0%).

A chatter who typed any explicit tag bypasses mood inference —
their intent always wins:

```
HEY EVERYONE WHATS UP TODAY
↳ All-caps detected → prefixed with *megaphone,fast*

*voice:bob* HEY EVERYONE WHATS UP
↳ Has explicit tag → mood inference skipped → bob voice, normal volume
```

---

## Limits and safety

| Limit | Default | Configurable | Purpose |
|---|---|---|---|
| Tag pairs per message | 10 | Yes (Other tab, 1–20) | Excess strip silently. Hard ceiling: 20 (`MAX_TAGS_PER_MESSAGE`) |
| `MAX_SUB_DIRECTIVES_PER_TAG` | 8 | No (constant) | Sub-directives in a single compound |
| Per-user cooldown | 0 (off) | Yes (Soundbite Control) | Seconds between any one chatter's inline actions |
| Pause duration cap | 10 s | Yes (Other tab, 1–30 s) | Max total of the `*pause:N*` tags in one message |
| Wait offset cap | 30 s | Yes (Other tab, 1–30 s) | Max total of the `*wait:N*` sub-directives in one audio_mix compound |
| Volume cap | 200% | Yes (Other tab, 1–300%) | Max value for `*volume:N*` (foreground TTS / soundbite). Hard ceiling: 300% |
| Music volume cap | 100% | Yes (Other tab, 1–200%) | Max value for `*mvolume:N*` (music bed). Hard ceiling: 200% |
| Pan range | -1.0 to 1.0 | No (constant) | `*pan:X*` clamp |
| Preset body length | 200 chars | No (constant) | Body of a single inline preset |

When `MAX_TAGS_PER_MESSAGE` is hit, **excess tags get their content
stripped from the trailing text**. So `1 *fart* 2 *fart* ... 12
*fart*` plays 10 farts then speaks `"11 12"` instead of `"11 fart
12 fart"`.

Unknown soundbite names, unresolvable voice names and malformed values
(`*pause:abc*`) all drop silently — surrounding text continues to
speak. Invalid syntax such as `*/*` or `*:foo*` is not a tag at all:
it stays in the spoken text as typed and the voice reads it (how the
asterisks and colon sound depends on the voice), the same as any
other misconfigured asterisk wrap (audible-but-harmless). When inline
tags are off or the chatter is on cooldown, every `*...*` wrap,
these included, is stripped before speaking.

`**bold**` and `***triple***` chat emphasis is **never** consumed by
the parser. Only true single-asterisk pairs trigger.

---

## Examples cookbook

### Comedic timing

```
chatter: wait for it *pause:1.5* boom
TTS:     "wait for it" → 1.5 s silence → "boom"
```

```
chatter: nothing happens *pause:2,airhorn*
TTS:     "nothing happens" → 2 s silence → airhorn
```

### Multi-voice dialogue

```
chatter: Alice: *voice:alice* hi everyone *voice:main* and Bob: *voice:bob* hello back
TTS:     "Alice:" → "hi everyone" (alice) → "and Bob:" → "hello back" (bob)
```

### Spatial dialogue with pan

```
chatter: *voice:alice,pan:left* hey friend *voice:bob,pan:right* yo what's up
TTS:     "hey friend" panned left in alice's voice → "yo what's up" panned right in bob's voice
```

### Effect stacking

```
chatter: *radio,echo* breaking news from far away
TTS:     "breaking news from far away" with both radio + echo effects chained
```

### Rare sound surprise (weighted)

Streamer config: 3 normal farts at weight=10, 1 godzilla fart at
weight=1.

```
chatter: *fart*
plays:   one of the 3 normal farts ~95% of the time, the rare godzilla fart ~5%
```

### Tied modifier auto-cleanup

```
chatter: *slow,voice:wizard* casting spell *voice:main* the spell ends
TTS:     "casting spell" (wizard, slow — tied)
       → "the spell ends" (default voice, default speed — tied slow auto-cleared)
```

### Bare cursor persists across voice changes

```
chatter: *slow* a *voice:bob* b *voice:main* c
TTS:     "a" (default, slow) → "b" (bob, slow) → "c" (default, slow)
       — bare *slow* is NOT tied, so voice changes don't clear it
```

### Volume contrast

```
chatter: *volume:30* shh listen carefully *volume:140* THIS IS LOUD
TTS:     "shh listen carefully" at 30% → "THIS IS LOUD" at 140%
```

### Whisper effect

```
chatter: i'll tell you a secret *whisper,slow* don't tell anyone */effect*
TTS:     "i'll tell you a secret" (default) → "don't tell anyone" (whisper + slow) → ...
```

### Stutter intro

```
chatter: *stutter,fart*
plays:   fart with first 100 ms repeated 3 times — "f-f-f-fart" feel
```

### Pitch demon

```
chatter: *voice:bob,pitch:demon* I have come from the abyss
TTS:     "I have come from the abyss" in bob's voice, pitch-shifted way down
```

### Inline preset macro

Streamer config: `hype → voice:announcer,fast,megaphone`

```
chatter: welcome to *preset:hype* THE MAIN EVENT *voice:main* alright that's enough
TTS:     "welcome to" (default)
       → "THE MAIN EVENT" (announcer voice, fast, megaphone — all tied)
       → "alright that's enough" (default — tied modifiers cleared by voice change)
```

### Stacked effects + pan + tied voice

```
chatter: *voice:demon,cave,echo,pan:left:0.3* I am the voice in your left ear *voice:main* it's gone
TTS:     "I am the voice in your left ear" (demon voice, cave+echo chain, panned 30% left — all tied)
       → "it's gone" (default — all tied modifiers cleared by voice change)
```

### Tightly-mixed sound cue with `wait`

```
chatter: I draw my pistol *loadsgun* *shoots,wait:0.5,bodyfall*
plays:   "I draw my pistol" → loadsgun → mixed cue:
           shoots starts at 0.0s, bodyfall starts at 0.5s (overlapping the gun's echo)
```

Without `wait`, `*shoots* *bodyfall*` would have an audible
~5–50 ms gap between the two soundbites from the inter-item
`sd.play()` boundary. With `wait:0.5`, the second sound lands in
the tail of the first for a punchy, cinematic cue.

### Wait + voice → TTS overlapping the sound tail

The same `wait:N` mechanism extends to a trailing voice change:
the text immediately after the compound gets pulled into the same
mix buffer at the trailing offset, so a voice line can start
mid-cue while the sounds are still echoing.

```
chatter: *shoots,wait:0.3,bodyfall,wait:0.3,voice:deckard cain* Next time put the cookie down.
plays:   shoots @ 0.0s
       → bodyfall @ 0.3s (mixed with shoots tail)
       → "Next time put the cookie down." in deckard cain @ 0.6s
         (mixed with bodyfall tail — TTS starts before bodyfall ends)
```

The trailing text doesn't replay AFTER the cue — it's baked into
the same buffer. Single `sd.play` call, no inter-item gap.

### Whole-message bare command

```
chatter: !fart
plays:   fart sound, no TTS for the message
```

The `!name` command is a stand-alone alternative to `*name*`. Same
soundbite, same lookup, same cooldown — but the message itself
isn't spoken. Use this when you JUST want the sound.

### Music + voice scene (the radio drama mode)

Streamer config: music clips `calm` and `chase` configured in
**Chat Settings → Music**.

```
chatter: *music:calm,voice:spy* sure hope I don't get seen
       → *voice:guard* intruder alert! *music:chase,alert*
       → *voice:spy* I better run! *runningfootsteps*
plays:
  calm music starts → "sure hope I don't get seen" (spy voice, calm bed)
  → "intruder alert!" (guard voice, calm still under)
  → music swap to chase + alert soundbite (chase music underneath)
  → "I better run!" (spy voice, chase music)
  → runningfootsteps soundbite (chase music)
  end-of-message → music stops
```

The whole scene is one chat message. Voice cursors switch in-line,
music swaps at scripted points, soundbites punctuate the action.
A complete radio-drama beat in a single chat line.

### Music with modifier stack (the cinematic mode)

```
chatter: *music:chase,mvolume:0.5,mspeed:fast,mdsp:bass,mfadein:1.5* the heist begins
plays:
  chase music starts at 50% gain, 1.3× speed, bass-boosted, fading in over 1.5 s
  → "the heist begins" (TTS plays over the shaped music bed)
  end-of-message → music stops
```

Mid-message tweaks:

```
chatter: *music:idle* normal volume *mvolume:0.2* now quieter *mvolume:0.8* now louder
plays:
  idle starts (default ~30% gain)
  → "normal volume" with default music level
  → music drops to 20% gain
  → "now quieter" with music dimmed
  → music jumps to 80% gain
  → "now louder" with music more prominent
  end-of-message → music stops + override resets
```

Pan music left while a voice plays centered:

```
chatter: *music:idle,mpan:left* the music is over there *voice:bob* I'm here in the middle
plays:
  idle music plays panned left
  → "the music is over there" (centered TTS, music left)
  → voice change to bob; music keeps panning left
  → "I'm here in the middle" (centered bob TTS, music still left)
```

Music-only pause (TTS keeps speaking):

```
chatter: *music:rain* it's raining outside *mpause:2* but inside *mfadeout:1* it's calm
plays:
  rain music starts → "it's raining outside" (with rain bed)
  → music goes silent for ~2 s; TTS continues: "but inside" (no music)
  → music resumes (where it left off) → "it's calm" begins
  → fadeout starts → music fades over 1 s while last words finish
  end-of-message → music already gone
```

---

## Inline tags in intro stingers

Intro stinger TTS templates (Chat Settings → Intro Stingers, kind
= TTS) support inline tags. So this template:

```
{nick} has entered the chat. Beware his power! *farts*
```

…produces:
1. TTS: `"unwarymouse has entered the chat. Beware his power!"` (in
   the streamer's announcer voice)
2. Audio: the fart soundbite

Other inline-tag forms also work in stinger templates:

| Template | Behavior |
|---|---|
| `*voice:hype* welcome {nick}!` | Switch voice mid-stinger to "hype" |
| `*preset:big_entrance* {nick} just joined!` | Apply a configured preset |
| `*megaphone* {nick} HAS ENTERED THE CHAT` | Megaphone effect on the announcement |
| `Hey {nick} *pause:0.5* welcome to the stream` | Dramatic pause beat |

When a TTS-kind stinger fires, the chatter's own first chat message
collapses its prefix from `"unwarymouse says <body>"` to just
`"says <body>"` — the stinger already said the name, no need to
repeat. (Soundbite-only stingers don't say the name, so the prefix
stays full.)

---

## Streamer-side configuration

All inline-tag and soundbite configuration lives in **Chat Settings**.
Open it from the menu bar (Settings → Twitch Chat) or from the
Twitch tab.

### Soundbites tab

- **Allow chat soundbites** — master gate for the whole inline-tag
  system. Off = tags strip silently from spoken text.
- **Soundbites list** — name → filename → weight. Multiple rows can
  share a name (random pool).
- **Soundbite aliases** — alias name → existing soundbite name
  (single step).

### Soundbite Control tab

- **Per User Cooldown (sec)** — throttle individual chatters. 0 =
  off.
- **Maximum Pause Duration (sec)** — cap on the total of a message's
  `*pause:N*` tags. Default 10 s, range 1–30 s.

### Music tab

- **Add / Edit / Remove** music clips. Each is a `name → file`
  mapping; chatters trigger via `*music:<name>*`.
- **Music gain slider** controls how loud all music plays under
  the foreground voice (default 30%).
- Hot reload watches the `music/` folder.

### Inline Presets tab

- **Add / Edit / Remove** preset macros. Each is a `name → body`
  mapping where body is a compound-tag string.

### Other tab

- **Voice mood inference** — auto-prepend `*megaphone,fast*` or
  `*whisper,slow*` based on caps/ellipsis patterns.
- **Pronunciation dictionary** — phonetic spelling for proper nouns
  / tech terms (built-in dict).
- **Basic autocorrect** — fix common typos before TTS (built-in
  dict).
- **Expand abbreviations, slang, and numbers** — the existing text
  normalization toggle.

### setVoice Pool tab

When non-empty, **restricts** which voices `*voice:<name>*` and
`!setvoice <name>` can resolve. Each entry maps a chatter-typed
shorthand to a discovered voice. Empty pool = free-form lookup over
every voice (legacy behavior).

### Filters tab

- **Word count limit** and **Word char limit** — these now **exempt
  inline tags**. A tag like `*voice:bosmer*` doesn't count as a word
  toward the word count and isn't dropped by the per-word char cap.

---

## Testing your inline tag setup

The TTS tab's **Test** button has a dual mode based on the
**Use chat filters** checkbox:

- **Unchecked (default)** — speaks the entire text area as one TTS
  item in the Main Voice. Inline tags are read literally (e.g.
  `*fart*` is spoken as the word "fart"). Useful for testing the
  voice itself.
- **Checked** — splits the text by **newlines** and treats each
  line as a separate chat-style message. Each line goes through
  the full chat filter pipeline AND the inline-tag orchestrator.
  Cooldown is bypassed automatically.

Multi-line test example:

```
i love beans *fart*
*voice:bosmer* me too *fart*
*voice:dagothur,cave* i am the bringer of woe *fart*
```

Each line plays as if a different chatter typed it. Voice cursors
reset between lines (they don't bleed over).

The **Stop** button cancels the entire test queue at once (in
multi-line mode) or just the single item (in verbatim mode).

---

## FAQ

**Q: Can I put inline tags inside `**bold**`?**

A: No. `**bold**` and `***triple***` wraps are explicitly excluded
from the inline-tag regex. Use single asterisks for tags, double
or triple for chat emphasis. They coexist:

```
chatter: this is **bold** and this is *fart* a soundbite
```

The `**bold**` is left in the text (TTS reads it without the
asterisks). The `*fart*` plays the soundbite.

**Q: How many tags can a single message have?**

A: 10 tag pairs by default, configurable in **Chat Settings →
Other → Maximum inline tags per message** (range 1–20; the constant
`MAX_TAGS_PER_MESSAGE = 20` is the hard ceiling). Each pair can
pack 8 sub-directives (`MAX_SUB_DIRECTIVES_PER_TAG`). Excess tags
strip silently — only the tag content is removed, not the
surrounding text.

**Q: Why isn't `*pan:left, 0.4*` working?**

A: The comma is the compound-tag separator, so `*pan:left, 0.4*`
parses as a compound `[pan:left, 0.4]` — and `0.4` isn't a
recognized directive. Use `*pan:left:0.4*` (colon as inner
separator) or `*pan:-0.4*` (signed numeric).

**Q: Why does my soundbite play at default speed even though I have
`*slow*` active?**

A: Bare soundbites (`*name*` alone) intentionally ignore the speed
cursor — otherwise active `*slow*` would slow every soundbite in the
message, which is rarely what chatters want. Use the compound form
`*slow,name*` to play a single sound at a modified speed.

**Q: How do I close just one effect from a stack like
`*radio,echo*`?**

A: Use the per-effect close form: `*/radio*` removes just radio,
leaving echo active. `*/echo*` removes just echo. Compound closes
also work: `*/radio,/echo*` removes both in one tag pair.

The umbrella `*/effect*` still clears the ENTIRE chain at once if
you want to wipe everything regardless of what's stacked. And
`*/pitch*` is special — it removes all four `pitch_*` variants
(high/low/chipmunk/demon) since they share a `param_name`.

To swap chains mid-message, use `*newchain,...*` to replace, or
`*/effect*` followed by a fresh open tag.

**Q: What happens if I type `*fart*` but the streamer doesn't have a
fart soundbite?**

A: The tag silently drops. Surrounding text still plays. No status
message in chat (you might not even know the streamer doesn't have
one configured).

**Q: Can multiple chatters' soundbites overlap?**

A: No. All audio (TTS + soundbites + delays) plays through one
serial queue. Two chatters firing soundbites simultaneously means
the second one queues and plays after the first finishes. This is
intentional — overlapping audio is harder for streamers to react
to.

**Q: Can I see what tags fired and which random soundbite was
picked?**

A: Yes. The TTS tab's **Status log** dialog (TTS tab → *Status
log*) captures every inline trigger:

```
Pause 1.5s from alice
Voice change from alice -> [Piper] arnold
Soundbite *farts* (alias -> fart) from alice -> fart3.mp3  [@70%, radio]
Soundbite *fart* from bob -> fart1.mp3
Inline tags from alice suppressed: cooldown (52s left).
```

Modifier annotations (`@70%`, `radio`, `pan L0.30`) show up in the
square-bracket suffix when the trigger had non-default settings.

**Q: My DSP effect sounds wrong. What should I check?**

A: Most effects are designed for typical TTS frequency content
(80 Hz – 5 kHz). A few notes:

- `*megaphone*` does a 500–3500 Hz bandpass. A pure 1 kHz tone (or
  any single-frequency signal outside that band) will sound silent.
  Speech has broadband content so it's audible.
- `*whisper*` heavily attenuates voiced content — applied to a
  steady tone it sounds nearly silent.
- `*pitch:chipmunk*` and `*pitch:demon*` use the sample-rate trick,
  so the audio also speeds up / slows down. That's the intended
  side effect — proper time-stretch (without pitch change) would
  add audible artifacts.
- Effects in a stack run left-to-right. `*radio,echo*` plays radio
  first then echoes the radio output. `*echo,radio*` echoes first
  then applies radio to the echoed result — sounds different.

**Q: Can I add a new DSP effect myself?**

A: Yes, if you build from source. Effects live in one table in
`src/Yacr.Audio/Effects/AudioEffects.cs` and their names in
`src/Yacr.Core/InlineTags/EffectCatalog.cs`. Add an entry to both
and the parser, the dispatcher, compound handling and the close-tag
set pick it up.

**Q: Why is my message getting cut off at 10 tags / 8 sub-directives?**

A: Those are deliberate caps to bound audio spam. The tag cap is
configurable in **Chat Settings → Other → Maximum inline tags per
message** (default 10, range 1–20). The sub-directive cap is fixed
at 8 (`MAX_SUB_DIRECTIVES_PER_TAG`). With the defaults the worst
case is 10 pairs × up to 8 sub-pieces each = 80 directives in
one message — already more than enough for any realistic use. The
sound side is bounded by the per-user cooldown.

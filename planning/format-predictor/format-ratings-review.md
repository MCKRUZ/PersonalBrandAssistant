# Format ratings to confirm (owner question Q6)

**Confirmed by the owner on 2026-12-22, unchanged.** The database records this when `scripts/confirm-format-ratings.sql` is run once after the first deploy.

These are the ratings for the 45 formats the Format Predictor will track. They are shown beside each format's odds later and are never mixed into the odds.

- **AI feasibility (1 to 5):** 5 means today's AI tools can make nearly the whole video. 1 means it needs real filming or a person's hands on camera.
- **Work per video (1 to 5):** 1 means minutes of your time per video. 5 means days.
- **Length:** what the format usually is. Short means mostly Shorts, Long means mostly full-length videos, Either means both are common.
- **Plain controls:** six deliberately dull formats are included on purpose. If the predictor rates them as good bets, that tells us the predictor is wrong, not that rain sounds are a great business.

To change a rating, a length or a format's search words, tell me the row number and the new value. To drop a format, tell me the row number.

| # | Format | Length | AI feasibility | Work per video | What it is |
| --- | --- | --- | --- | --- | --- |
| 1 | Narrated history documentary | Long | 4 | 4 | A narrator tells a historical story over archive images, maps and stock footage. Long-form and research-heavy. |
| 2 | True crime narration | Long | 4 | 4 | A narrated retelling of a real criminal case over photos, documents and B-roll. Darker in tone than history documentaries. |
| 3 | Reddit story narration over gameplay | Either | 5 | 1 | A synthetic voice reads a forum story while unrelated gameplay or satisfying footage plays underneath. |
| 4 | Top 10 list video | Long | 5 | 2 | A countdown of ten items on one theme, each with a short narrated segment over stock clips. |
| 5 | Motivational quotes over stock footage | Short | 5 | 1 | Short quotes read or shown as text over cinematic stock footage and music. |
| 6 | Philosophy explainer | Long | 4 | 3 | A narrated walk through one philosophical idea or thinker, illustrated with art and simple graphics. |
| 7 | Animated science explainer | Long | 3 | 4 | A narrated explanation of a science topic carried by custom 2D or 3D animation rather than stock footage. |
| 8 | Space and universe explainer | Either | 4 | 3 | Narrated facts about planets, stars and cosmology over space imagery and renders. |
| 9 | Scary story narration | Long | 4 | 3 | A slow, atmospheric narration of a fictional horror story over dark imagery and ambient sound. |
| 10 | Sleep story | Long | 5 | 2 | A calm, deliberately slow narration meant to help viewers fall asleep, over dim static or slow visuals. |
| 11 | Lo-fi or ambient music mix | Long | 4 | 1 | A long mix of original or licensed background music over a looping illustration. |
| 12 | Rain and white-noise loop (plain control) | Long | 5 | 1 | Hours of rain, fan or white noise over a still or looping image. No narration and no music. |
| 13 | Silent screen recording (plain control) | Long | 2 | 2 | A plain recording of a computer screen showing how to do a task, with no voice and at most on-screen text. |
| 14 | Public-domain photo slideshow with captions (plain control) | Long | 5 | 1 | Archive photos shown one after another with short captions and quiet music. No narration. |
| 15 | Software tutorial with voiceover | Long | 2 | 3 | A screen recording of an application with a voiceover explaining each step. Unlike the silent version, it is narrated. |
| 16 | Coding tutorial | Long | 2 | 4 | Code written and explained on screen with a voiceover, usually building a small project. |
| 17 | AI news roundup | Either | 4 | 3 | A narrated summary of recent AI announcements and tools over screenshots and B-roll. |
| 18 | Tech product comparison | Long | 3 | 3 | Two or more gadgets compared side by side with spec tables, product imagery and a verdict, without a presenter on camera. |
| 19 | Stock market news recap | Long | 4 | 3 | A narrated recap of market moves with charts and headlines. |
| 20 | Personal finance explainer | Long | 4 | 3 | A narrated explanation of budgeting, saving or investing basics with simple graphics. |
| 21 | Animated book summary | Long | 4 | 3 | The main ideas of one non-fiction book narrated over simple animation or drawings. |
| 22 | Movie recap | Long | 3 | 4 | A narrated plot summary of a film or series. Depends on short clips, so fair-use risk is higher. |
| 23 | Gameplay with no commentary (plain control) | Long | 1 | 2 | Raw captured gameplay with game audio only. No voice, no edits beyond trimming. |
| 24 | Game tips and guides | Either | 2 | 3 | Gameplay footage with a voiceover or text explaining strategies, builds or secrets. |
| 25 | Minecraft build timelapse | Either | 1 | 3 | A sped-up recording of a Minecraft build from start to finish, often with music. |
| 26 | Oddly satisfying clips | Short | 2 | 2 | Short loops of cutting, pouring, sorting or machines, chosen to be pleasant to watch. |
| 27 | Hands-only cooking recipe | Either | 1 | 4 | A recipe filmed from above showing only hands and food, with kitchen sounds and on-screen text. |
| 28 | Hands-only DIY or craft | Either | 1 | 4 | A craft or home project filmed showing only hands and materials, without narration. |
| 29 | Drawing or painting timelapse | Either | 1 | 4 | A sped-up recording of an artwork being made, on paper or a tablet, with music. |
| 30 | AI art showcase | Short | 5 | 1 | A sequence of AI-generated images on one theme set to music, sometimes with prompts shown. |
| 31 | Map and geography explainer | Long | 3 | 4 | A narrated explanation of a place, border or region built around animated maps. |
| 32 | Animated data comparison | Either | 4 | 2 | An animated chart comparing values over time or by size, with music and little or no narration. |
| 33 | Countdown timer video (plain control) | Long | 5 | 1 | A plain on-screen countdown of a fixed length, sometimes with an alarm at the end. |
| 34 | Vocabulary flashcards | Either | 4 | 2 | Words or phrases in another language shown and spoken one after another, with translations. |
| 35 | Trivia quiz | Either | 5 | 2 | Questions shown on screen with a countdown before each answer is revealed. |
| 36 | Riddles and brain teasers | Short | 5 | 1 | A short riddle or visual puzzle with a pause before the answer. |
| 37 | Did-you-know fact shorts | Short | 5 | 1 | One surprising fact per short video, read over a matching stock clip. |
| 38 | Guided meditation | Long | 4 | 2 | A calm voice leads a meditation or breathing exercise over slow visuals and soft sound. |
| 39 | Public-domain audiobook reading (plain control) | Long | 5 | 1 | A full reading of an out-of-copyright book over a still cover image. |
| 40 | Hands-only unboxing | Either | 1 | 3 | A product opened and shown on a table, filmed showing only hands, with natural sound. |
| 41 | City walking tour POV | Long | 1 | 3 | A long, steady first-person walk through a city, with street sound and no narration. |
| 42 | Whiteboard animation explainer | Long | 3 | 4 | A narrated explanation drawn line by line on a virtual whiteboard. |
| 43 | Stick-figure animated comedy | Short | 2 | 4 | Short comedic sketches animated with simple stick figures and voice or text. |
| 44 | Psychology facts | Either | 5 | 2 | Narrated claims about human behaviour over stock footage, often as short lists. |
| 45 | Mythology stories | Long | 4 | 3 | A narrated retelling of a myth or legend over paintings and illustrations. |

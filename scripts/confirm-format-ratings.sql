-- Records the owner's confirmation (2026-12-22, owner question Q6) of the 45 proposed format ratings.
-- Run once, after the first deploy has started the API so the startup seed has inserted the formats.
-- A row is confirmed only if its ratings still equal the values the owner reviewed, so a format
-- edited since the review stays Proposed. Safe to run twice. RatingStatus: 0 = Proposed, 1 = ConfirmedByOwner.
BEGIN;

UPDATE "FormatDefinitions" AS f
SET "RatingStatus" = 1
FROM (VALUES
    ('history-documentary', 4, 4),
    ('true-crime-narration', 4, 4),
    ('reddit-story-narration', 5, 1),
    ('top-10-listicle', 5, 2),
    ('motivational-quotes', 5, 1),
    ('philosophy-explainer', 4, 3),
    ('science-explainer-animation', 3, 4),
    ('space-explainer', 4, 3),
    ('scary-story-narration', 4, 3),
    ('sleep-story', 5, 2),
    ('lofi-ambient-music', 4, 1),
    ('rain-white-noise', 5, 1),
    ('silent-screen-recording', 2, 2),
    ('public-domain-photo-slideshow', 5, 1),
    ('software-tutorial-voiceover', 2, 3),
    ('coding-tutorial', 2, 4),
    ('ai-news-roundup', 4, 3),
    ('tech-comparison', 3, 3),
    ('stock-market-recap', 4, 3),
    ('personal-finance-explainer', 4, 3),
    ('book-summary', 4, 3),
    ('movie-recap', 3, 4),
    ('gameplay-no-commentary', 1, 2),
    ('game-tips-guide', 2, 3),
    ('minecraft-build-timelapse', 1, 3),
    ('oddly-satisfying', 2, 2),
    ('hands-only-cooking', 1, 4),
    ('hands-only-diy-craft', 1, 4),
    ('drawing-timelapse', 1, 4),
    ('ai-art-showcase', 5, 1),
    ('geography-map-explainer', 3, 4),
    ('bar-chart-race', 4, 2),
    ('countdown-timer', 5, 1),
    ('vocabulary-flashcards', 4, 2),
    ('trivia-quiz', 5, 2),
    ('riddles-brain-teasers', 5, 1),
    ('did-you-know-facts', 5, 1),
    ('guided-meditation', 4, 2),
    ('public-domain-audiobook', 5, 1),
    ('hands-only-unboxing', 1, 3),
    ('city-walking-tour', 1, 3),
    ('whiteboard-explainer', 3, 4),
    ('stick-figure-animation', 2, 4),
    ('psychology-facts', 5, 2),
    ('mythology-stories', 4, 3)
) AS reviewed("Key", "AiFeasibility", "WorkPerVideo")
WHERE f."Key" = reviewed."Key"
  AND f."AiFeasibility" = reviewed."AiFeasibility"
  AND f."WorkPerVideo" = reviewed."WorkPerVideo"
  AND f."RatingStatus" = 0;

-- Expect 45 confirmed rows after the first run.
SELECT count(*) AS confirmed FROM "FormatDefinitions" WHERE "RatingStatus" = 1;

COMMIT;

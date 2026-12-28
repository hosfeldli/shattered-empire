/**
 * The wave mode's player-facing names on the server, in one place (baseui 2026-12-28b; the user picked "Black Tide").
 * Notifications, reward and wave texts, refusal reasons, AI chatter, unit names and rule names read these; the client's
 * match is unity/.../UI/ModeNames.cs. Internal ids (blight*, horde, mire*.js, match-rule keys) keep their old names.
 * test/modeNames.test.js fails when a player-facing server string says "Mire" or "Blight" directly.
 */
export const MODE_NAME = 'Black Tide';                 // the mode: "Black Tide survival", "Black Tide outbreak"
export const ENEMY_NAME = 'The Black Tide';            // the enemy as a title or at the start of a sentence
export const ENEMY_LOWER = 'the Black Tide';           // the enemy inside a sentence
export const HEART_NAME = 'Heart of the Black Tide';   // the Purge's last target
export const HIVE_NAME = 'Black Tide hive';

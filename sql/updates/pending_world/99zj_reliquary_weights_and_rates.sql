-- Weight non-Voidborn reliquary vault reward pools by PoE item rarity / boss pool rarity,
-- and make all 14 Reliquary Keys 15x-30x rarer (inversely scaled by vault pool size).
ALTER TABLE reliquary_vault_rewards ADD COLUMN weight REAL NOT NULL DEFAULT 1.0;

-- Ancient Reliquary (3_ClassicTreasury, 36 items)
UPDATE reliquary_vault_rewards SET weight = 100.0 WHERE area_id = '3_ClassicTreasury' AND reward IN ('Silverbranch', 'Tabula Rasa', 'Quill Rain');
UPDATE reliquary_vault_rewards SET weight = 80.0 WHERE area_id = '3_ClassicTreasury' AND reward IN ('Meginord''s Girdle', 'Facebreaker', 'Dream Fragments', 'Perandus Blazon');
UPDATE reliquary_vault_rewards SET weight = 45.0 WHERE area_id = '3_ClassicTreasury' AND reward IN ('Goldwyrm', 'Maligaro''s Virtuosity', 'Rainbowstride', 'The Anvil', 'Saffell''s Frame', 'The Searing Touch');
UPDATE reliquary_vault_rewards SET weight = 30.0 WHERE area_id = '3_ClassicTreasury' AND reward IN ('The Bringer of Rain', 'Lioneye''s Glare', 'Eye of Chayula', 'Prism Guardian', 'Rumi''s Concoction', 'Brinerot Whalers');
UPDATE reliquary_vault_rewards SET weight = 14.0 WHERE area_id = '3_ClassicTreasury' AND reward IN ('Cloak of Defiance', 'The Covenant', 'Kintsugi', 'Lightning Coil', 'Thunderfist', 'Reach of the Council');
UPDATE reliquary_vault_rewards SET weight = 8.0 WHERE area_id = '3_ClassicTreasury' AND reward IN ('Mjölner', 'Shavronne''s Wrappings', 'Taste of Hate', 'Vessel of Vinktar', 'Void Battery', 'Voll''s Devotion', 'Windripper', 'Aegis Aurora');
UPDATE reliquary_vault_rewards SET weight = 3.0 WHERE area_id = '3_ClassicTreasury' AND reward = 'Kaom''s Heart';
UPDATE reliquary_vault_rewards SET weight = 1.0 WHERE area_id = '3_ClassicTreasury' AND reward = 'Soul Taker';
UPDATE reliquary_vault_rewards SET weight = 0.5 WHERE area_id = '3_ClassicTreasury' AND reward = 'Headhunter';

-- Timeworn Reliquary (ClassicTreasury_2, 38 items)
UPDATE reliquary_vault_rewards SET weight = 80.0 WHERE area_id = 'ClassicTreasury_2' AND reward IN ('Perseverance', 'Shadows and Dust', 'Rigwald''s Savagery');
UPDATE reliquary_vault_rewards SET weight = 55.0 WHERE area_id = 'ClassicTreasury_2' AND reward IN ('Darkness Enthroned', 'Lightpoacher', 'Tombfist', 'Bubonic Trail', 'Megalomaniac', 'Cinderswallow Urn');
UPDATE reliquary_vault_rewards SET weight = 40.0 WHERE area_id = 'ClassicTreasury_2' AND reward IN ('The Halcyon', 'The Pandemonius', 'Xoph''s Blood', 'Presence of Chayula', 'Berek''s Respite');
UPDATE reliquary_vault_rewards SET weight = 22.0 WHERE area_id = 'ClassicTreasury_2' AND reward IN ('Craiceann''s Carapace', 'Crown of the Tyrant', 'Aul''s Uprising', 'The Surrender', 'Shroud of the Lightless');
UPDATE reliquary_vault_rewards SET weight = 12.0 WHERE area_id = 'ClassicTreasury_2' AND reward IN ('Inspired Learning', 'Unnatural Instinct', 'Rigwald''s Quills', 'Voll''s Devotion', 'Badge of the Brotherhood', 'Farrul''s Fur', 'Paradoxica');
UPDATE reliquary_vault_rewards SET weight = 4.5 WHERE area_id = 'ClassicTreasury_2' AND reward IN ('Dialla''s Malefaction', 'Ralakesh''s Impatience', 'Yoke of Suffering', 'Uul-Netol''s Vow', 'Svalinn', 'Voices');
UPDATE reliquary_vault_rewards SET weight = 0.8 WHERE area_id = 'ClassicTreasury_2' AND reward IN ('Defiance of Destiny', 'The Squire');
UPDATE reliquary_vault_rewards SET weight = 0.5 WHERE area_id = 'ClassicTreasury_2' AND reward IN ('Headhunter', 'Kalandra''s Touch');
UPDATE reliquary_vault_rewards SET weight = 0.4 WHERE area_id = 'ClassicTreasury_2' AND reward IN ('Mageblood', 'Original Sin');

-- Vaal Reliquary (ClassicTreasury_Vaal, 34 items)
UPDATE reliquary_vault_rewards SET weight = 90.0 WHERE area_id = 'ClassicTreasury_Vaal' AND reward = 'Atziri''s Promise';
UPDATE reliquary_vault_rewards SET weight = 80.0 WHERE area_id = 'ClassicTreasury_Vaal' AND reward = 'Vaal Caress';
UPDATE reliquary_vault_rewards SET weight = 60.0 WHERE area_id = 'ClassicTreasury_Vaal' AND reward IN ('Atziri''s Splendour', 'The Vertex');
UPDATE reliquary_vault_rewards SET weight = 40.0 WHERE area_id = 'ClassicTreasury_Vaal' AND reward IN ('Atziri''s Step', 'Doryani''s Invitation', 'String of Servitude', 'Triumvirate Authority', 'Architect''s Hand', 'Story of the Vaal');
UPDATE reliquary_vault_rewards SET weight = 30.0 WHERE area_id = 'ClassicTreasury_Vaal' AND reward IN ('Apep''s Slumber', 'Coward''s Chains', 'Dance of the Offered', 'Sacrificial Heart', 'Mask of the Spirit Drinker', 'Soul Catcher');
UPDATE reliquary_vault_rewards SET weight = 16.0 WHERE area_id = 'ClassicTreasury_Vaal' AND reward IN ('Doryani''s Catalyst', 'Doryani''s Fist', 'Doryani''s Prototype', 'Fate of the Vaal', 'Omeyocan', 'Shadowstitch');
UPDATE reliquary_vault_rewards SET weight = 10.0 WHERE area_id = 'ClassicTreasury_Vaal' AND reward IN ('Atziri''s Acuity', 'Atziri''s Reflection', 'Apep''s Supremacy', 'Coward''s Legacy', 'Mask of the Stitched Demon', 'Slavedriver''s Hand', 'Soul Ripper');
UPDATE reliquary_vault_rewards SET weight = 3.5 WHERE area_id = 'ClassicTreasury_Vaal' AND reward IN ('Atziri''s Disfavour', 'Atziri''s Rule', 'Zerphi''s Heart');
UPDATE reliquary_vault_rewards SET weight = 2.0 WHERE area_id = 'ClassicTreasury_Vaal' AND reward = 'Pledge of Hands';
UPDATE reliquary_vault_rewards SET weight = 1.0 WHERE area_id = 'ClassicTreasury_Vaal' AND reward = 'The Adorned';

-- Uber Venarius (UberVenariusVault, 14 items)
UPDATE reliquary_vault_rewards SET weight = 50.0 WHERE area_id = 'UberVenariusVault' AND reward IN ('Circle of Nostalgia', 'Circle of Anguish', 'Circle of Fear', 'Circle of Guilt', 'Circle of Regret');
UPDATE reliquary_vault_rewards SET weight = 40.0 WHERE area_id = 'UberVenariusVault' AND reward = 'Storm''s Gift';
UPDATE reliquary_vault_rewards SET weight = 25.0 WHERE area_id = 'UberVenariusVault' AND reward IN ('Garb of the Ephemeral', 'Offering to the Serpent');
UPDATE reliquary_vault_rewards SET weight = 18.0 WHERE area_id = 'UberVenariusVault' AND reward IN ('Nebulis', 'Rational Doctrine');
UPDATE reliquary_vault_rewards SET weight = 12.0 WHERE area_id = 'UberVenariusVault' AND reward IN ('Circle of Ambition', 'Mask of the Tribunal', 'Perepiteia');
UPDATE reliquary_vault_rewards SET weight = 4.0 WHERE area_id = 'UberVenariusVault' AND reward = 'Bottled Faith';

-- Uber Eater of Worlds (UberEaterOfWorldsVault, 7 items)
UPDATE reliquary_vault_rewards SET weight = 60.0 WHERE area_id = 'UberEaterOfWorldsVault' AND reward = 'Ravenous Passion';
UPDATE reliquary_vault_rewards SET weight = 50.0 WHERE area_id = 'UberEaterOfWorldsVault' AND reward = 'Inextricable Fate';
UPDATE reliquary_vault_rewards SET weight = 40.0 WHERE area_id = 'UberEaterOfWorldsVault' AND reward = 'The Gluttonous Tide';
UPDATE reliquary_vault_rewards SET weight = 15.0 WHERE area_id = 'UberEaterOfWorldsVault' AND reward = 'Ashes of the Stars';
UPDATE reliquary_vault_rewards SET weight = 6.0 WHERE area_id = 'UberEaterOfWorldsVault' AND reward = 'Forbidden Flesh';
UPDATE reliquary_vault_rewards SET weight = 3.0 WHERE area_id = 'UberEaterOfWorldsVault' AND reward = 'Melding of the Flesh';
UPDATE reliquary_vault_rewards SET weight = 2.0 WHERE area_id = 'UberEaterOfWorldsVault' AND reward = 'Nimis';

-- Uber Maven (UberMavenVault, 10 items)
UPDATE reliquary_vault_rewards SET weight = 50.0 WHERE area_id = 'UberMavenVault' AND reward = 'Viridi''s Veil';
UPDATE reliquary_vault_rewards SET weight = 40.0 WHERE area_id = 'UberMavenVault' AND reward = 'Legacy of Fury';
UPDATE reliquary_vault_rewards SET weight = 22.0 WHERE area_id = 'UberMavenVault' AND reward = 'Impossible Escape';
UPDATE reliquary_vault_rewards SET weight = 18.0 WHERE area_id = 'UberMavenVault' AND reward IN ('Arn''s Anguish', 'Graven''s Secret', 'Olesya''s Delight');
UPDATE reliquary_vault_rewards SET weight = 14.0 WHERE area_id = 'UberMavenVault' AND reward = 'Grace of the Goddess';
UPDATE reliquary_vault_rewards SET weight = 7.0 WHERE area_id = 'UberMavenVault' AND reward = 'Doppelgänger Guise';
UPDATE reliquary_vault_rewards SET weight = 2.5 WHERE area_id = 'UberMavenVault' AND reward = 'Progenesis';
UPDATE reliquary_vault_rewards SET weight = 1.5 WHERE area_id = 'UberMavenVault' AND reward = 'Echoforge';

-- Uber Searing Exarch (UberSearingExarchVault, 8 items)
UPDATE reliquary_vault_rewards SET weight = 60.0 WHERE area_id = 'UberSearingExarchVault' AND reward = 'Dawnbreaker';
UPDATE reliquary_vault_rewards SET weight = 42.0 WHERE area_id = 'UberSearingExarchVault' AND reward = 'The Annihilating Light';
UPDATE reliquary_vault_rewards SET weight = 35.0 WHERE area_id = 'UberSearingExarchVault' AND reward = 'Dawnstrider';
UPDATE reliquary_vault_rewards SET weight = 25.0 WHERE area_id = 'UberSearingExarchVault' AND reward = 'Annihilation''s Approach';
UPDATE reliquary_vault_rewards SET weight = 16.0 WHERE area_id = 'UberSearingExarchVault' AND reward = 'Crystallised Omniscience';
UPDATE reliquary_vault_rewards SET weight = 6.0 WHERE area_id = 'UberSearingExarchVault' AND reward = 'Forbidden Flame';
UPDATE reliquary_vault_rewards SET weight = 3.0 WHERE area_id = 'UberSearingExarchVault' AND reward = 'Dissolution of the Flesh';
UPDATE reliquary_vault_rewards SET weight = 2.0 WHERE area_id = 'UberSearingExarchVault' AND reward = 'The Celestial Brace';

-- Uber Sirus (UberSirusVault, 7 items)
UPDATE reliquary_vault_rewards SET weight = 45.0 WHERE area_id = 'UberSirusVault' AND reward = 'Hands of the High Templar';
UPDATE reliquary_vault_rewards SET weight = 38.0 WHERE area_id = 'UberSirusVault' AND reward = 'Thread of Hope';
UPDATE reliquary_vault_rewards SET weight = 32.0 WHERE area_id = 'UberSirusVault' AND reward = 'Crown of the Inward Eye';
UPDATE reliquary_vault_rewards SET weight = 26.0 WHERE area_id = 'UberSirusVault' AND reward = 'The Tempest Rising';
UPDATE reliquary_vault_rewards SET weight = 20.0 WHERE area_id = 'UberSirusVault' AND reward = 'The Burden of Truth';
UPDATE reliquary_vault_rewards SET weight = 8.0 WHERE area_id = 'UberSirusVault' AND reward = 'Oriath''s End';
UPDATE reliquary_vault_rewards SET weight = 2.0 WHERE area_id = 'UberSirusVault' AND reward = 'The Saviour';

-- Uber Shaper (UberShaperVault, 9 items)
UPDATE reliquary_vault_rewards SET weight = 56.0 WHERE area_id = 'UberShaperVault' AND reward = 'Shaper''s Touch';
UPDATE reliquary_vault_rewards SET weight = 32.0 WHERE area_id = 'UberShaperVault' AND reward = 'Echoes of Creation';
UPDATE reliquary_vault_rewards SET weight = 30.0 WHERE area_id = 'UberShaperVault' AND reward IN ('Entropic Devastation', 'Voidwalker');
UPDATE reliquary_vault_rewards SET weight = 16.0 WHERE area_id = 'UberShaperVault' AND reward = 'The Tides of Time';
UPDATE reliquary_vault_rewards SET weight = 11.0 WHERE area_id = 'UberShaperVault' AND reward = 'Solstice Vigil';
UPDATE reliquary_vault_rewards SET weight = 4.0 WHERE area_id = 'UberShaperVault' AND reward = 'Dying Sun';
UPDATE reliquary_vault_rewards SET weight = 2.0 WHERE area_id = 'UberShaperVault' AND reward = 'Starforge';
UPDATE reliquary_vault_rewards SET weight = 1.5 WHERE area_id = 'UberShaperVault' AND reward = 'Sublime Vision';

-- Uber Uber Elder (UberUberElderVault, 11 items)
UPDATE reliquary_vault_rewards SET weight = 46.0 WHERE area_id = 'UberUberElderVault' AND reward = 'Call of the Void';
UPDATE reliquary_vault_rewards SET weight = 35.0 WHERE area_id = 'UberUberElderVault' AND reward IN ('Mark of the Elder', 'Mark of the Shaper');
UPDATE reliquary_vault_rewards SET weight = 25.0 WHERE area_id = 'UberUberElderVault' AND reward = 'Watcher''s Eye';
UPDATE reliquary_vault_rewards SET weight = 20.0 WHERE area_id = 'UberUberElderVault' AND reward = 'Voidfletcher';
UPDATE reliquary_vault_rewards SET weight = 10.0 WHERE area_id = 'UberUberElderVault' AND reward = 'Impresence';
UPDATE reliquary_vault_rewards SET weight = 8.0 WHERE area_id = 'UberUberElderVault' AND reward = 'Indigon';
UPDATE reliquary_vault_rewards SET weight = 5.0 WHERE area_id = 'UberUberElderVault' AND reward = 'The Eternity Shroud';
UPDATE reliquary_vault_rewards SET weight = 3.0 WHERE area_id = 'UberUberElderVault' AND reward = 'Disintegrator';
UPDATE reliquary_vault_rewards SET weight = 2.0 WHERE area_id = 'UberUberElderVault' AND reward = 'Voidforge';
UPDATE reliquary_vault_rewards SET weight = 1.5 WHERE area_id = 'UberUberElderVault' AND reward = 'Sublime Vision';

-- Uber Neglect (UberNeglectVault, 6 items)
UPDATE reliquary_vault_rewards SET weight = 45.0 WHERE area_id = 'UberNeglectVault' AND reward = 'Servant of Decay';
UPDATE reliquary_vault_rewards SET weight = 35.0 WHERE area_id = 'UberNeglectVault' AND reward = 'The Unseen Hue';
UPDATE reliquary_vault_rewards SET weight = 25.0 WHERE area_id = 'UberNeglectVault' AND reward = 'Coiling Whisper';
UPDATE reliquary_vault_rewards SET weight = 15.0 WHERE area_id = 'UberNeglectVault' AND reward = 'Enmity''s Embrace';
UPDATE reliquary_vault_rewards SET weight = 6.0 WHERE area_id = 'UberNeglectVault' AND reward = 'Starcaller';
UPDATE reliquary_vault_rewards SET weight = 2.5 WHERE area_id = 'UberNeglectVault' AND reward = 'Whispers of Infinity';

-- Uber Benevolence (UberBenevolenceVault_, 5 items)
UPDATE reliquary_vault_rewards SET weight = 45.0 WHERE area_id = 'UberBenevolenceVault_' AND reward = 'Bonemeld';
UPDATE reliquary_vault_rewards SET weight = 30.0 WHERE area_id = 'UberBenevolenceVault_' AND reward = 'The Dark Monarch';
UPDATE reliquary_vault_rewards SET weight = 25.0 WHERE area_id = 'UberBenevolenceVault_' AND reward = 'The Hallowed Monarch';
UPDATE reliquary_vault_rewards SET weight = 10.0 WHERE area_id = 'UberBenevolenceVault_' AND reward = 'Bound By Destiny';
UPDATE reliquary_vault_rewards SET weight = 2.5 WHERE area_id = 'UberBenevolenceVault_' AND reward = 'Wine of the Prophet';

-- Uber Ignorance (UberIgnoranceVault, 3 items)
UPDATE reliquary_vault_rewards SET weight = 65.0 WHERE area_id = 'UberIgnoranceVault' AND reward = 'Betrayal''s Sting';
UPDATE reliquary_vault_rewards SET weight = 15.0 WHERE area_id = 'UberIgnoranceVault' AND reward = 'Venarius'' Astrolabe';
UPDATE reliquary_vault_rewards SET weight = 3.0 WHERE area_id = 'UberIgnoranceVault' AND reward = 'Legacy of the Rose';

-- All 14 Reliquary Keys in GlobalRare: 15x-30x rarer than 8e-6, scaled inversely by vault pool size
INSERT OR REPLACE INTO drop_currency_sources (currency_id, source_kind, source_id, weight, drop_level, enabled, confidence, source, notes) VALUES
  ('Metadata/Items/MapFragments/VoidbornVaultKey', 'core', 'GlobalRare', 5.33e-07, 35, 1, 'estimated', 'EXile balance (15x rarer, 964 weighted outcomes)', 'Voidborn Reliquary Key'),
  ('Metadata/Items/MapFragments/340VaultKey', 'core', 'GlobalRare', 4.7e-07, 50, 1, 'estimated', 'EXile balance (17x rarer, 38-item pool)', 'Timeworn Reliquary Key'),
  ('Metadata/Items/MapFragments/ClassicVaultKey', 'core', 'GlobalRare', 4.6e-07, 35, 1, 'estimated', 'EXile balance (17.5x rarer, 36-item pool)', 'Ancient Reliquary Key'),
  ('Metadata/Items/MapFragments/VaalVaultKey', 'core', 'GlobalRare', 4.4e-07, 68, 1, 'estimated', 'EXile balance (18x rarer, 34-item pool)', 'Vaal Reliquary Key'),
  ('Metadata/Items/MapFragments/UberVenariusVaultKey', 'core', 'GlobalRare', 3.6e-07, 68, 1, 'estimated', 'EXile balance (22x rarer, 14-item pool)', 'Forgotten Reliquary Key'),
  ('Metadata/Items/MapFragments/UberUberElderVaultKey', 'core', 'GlobalRare', 3.3e-07, 68, 1, 'estimated', 'EXile balance (24x rarer, 11-item pool)', 'Decaying Reliquary Key'),
  ('Metadata/Items/MapFragments/UberMavenVaultKey', 'core', 'GlobalRare', 3.25e-07, 68, 1, 'estimated', 'EXile balance (24.5x rarer, 10-item pool)', 'Shiny Reliquary Key'),
  ('Metadata/Items/MapFragments/UberShaperVaultKey', 'core', 'GlobalRare', 3.2e-07, 68, 1, 'estimated', 'EXile balance (25x rarer, 9-item pool)', 'Cosmic Reliquary Key'),
  ('Metadata/Items/MapFragments/UberSearingExarchVaultKey', 'core', 'GlobalRare', 3.1e-07, 68, 1, 'estimated', 'EXile balance (26x rarer, 8-item pool)', 'Archive Reliquary Key'),
  ('Metadata/Items/MapFragments/UberEaterOfWorldsVaultKey', 'core', 'GlobalRare', 3.0e-07, 68, 1, 'estimated', 'EXile balance (26.5x rarer, 7-item pool)', 'Visceral Reliquary Key'),
  ('Metadata/Items/MapFragments/UberSirusVaultKey', 'core', 'GlobalRare', 3.0e-07, 68, 1, 'estimated', 'EXile balance (26.5x rarer, 7-item pool)', 'Oubliette Reliquary Key'),
  ('Metadata/Items/MapFragments/UberNeglectVaultKey', 'core', 'GlobalRare', 2.9e-07, 68, 1, 'estimated', 'EXile balance (27.5x rarer, 6-item pool)', 'Lonely Reliquary Key'),
  ('Metadata/Items/MapFragments/UberBenevolenceVaultKey', 'core', 'GlobalRare', 2.8e-07, 68, 1, 'estimated', 'EXile balance (28.5x rarer, 5-item pool)', 'Reverent Reliquary Key'),
  ('Metadata/Items/MapFragments/UberIgnoranceVaultKey', 'core', 'GlobalRare', 2.67e-07, 68, 1, 'estimated', 'EXile balance (30x rarer, 3-item pool)', 'Traumatic Reliquary Key');

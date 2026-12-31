
use std::{collections::BTreeSet, fmt::Write as _, fs, path::Path};

use serde::Deserialize;
use serde_json::{Map, Value, json};

pub const UI_STRETCH_SLOTS: [&str; 33] = [
    "panel",
    "plate",
    "dialog",
    "button-primary",
    "button-primary-pressed",
    "button-secondary",
    "button-secondary-pressed",
    "button-icon",
    "button-icon-pressed",
    "tab-bar",
    "tab-selected",
    "title-ribbon",
    "board-frame",
    "grid-well",
    "preview-tray",
    "slider-track",
    "slider-fill",
    "list-row",
    "toggle-track",
    "counter-track",
    "counter-fill",
    "counter-fill-done",
    "goal-plate",
    "tablet-armed",
    "moves-calm",
    "moves-warm",
    "moves-ember",
    "earn-panel",
    "tap-bubble",
    "chip",
    "card",
    "title-plate",
    "divider",
];

pub const UI_FIXED_SLOTS: [&str; 91] = [
    "grid-cell",
    "guardian-frame",
    "badge",
    "star-on",
    "star-off",
    "star-big",
    "slider-knob",
    "toggle-knob",
    "icon-hammer",
    "icon-totem",
    "icon-wave",
    "icon-reroll",
    "icon-pause",
    "icon-back",
    "icon-settings",
    "icon-close",
    "icon-kredit",
    "icon-home",
    "icon-campaign",
    "icon-profile",
    "icon-share",
    "icon-music",
    "icon-sound",
    "icon-lock",
    "icon-trophy",
    "icon-hammer-empty",
    "icon-totem-empty",
    "icon-wave-empty",
    "icon-reroll-empty",
    "icon-hourglass",
    "icon-crown",
    "icon-clock",
    "icon-play",
    "icon-retry",
    "icon-map",
    "icon-hourglass-empty",
    "icon-board-full",
    "icon-flag",
    "icon-plus",
    "icon-live",
    "icon-device",
    "icon-wallet",
    "coin-balance",
    "pack-1",
    "pack-10",
    "pack-25",
    "fx-glow",
    "fx-shard-1",
    "fx-shard-2",
    "fx-shard-3",
    "fx-shard-4",
    "fx-spark-1",
    "fx-spark-2",
    "fx-spark-3",
    "fx-sweep",
    "fx-mote",
    "fx-burst",
    "fx-ring-soft",
    "fx-star-flare",
    "fx-trail",
    "fx-halo",
    "fx-dim-ripple",
    "fx-shaft",
    "fx-vignette",
    "fx-press",
    "emblem-11",
    "emblem-12",
    "goal-score",
    "star-socket",
    "star-lit",
    "tap-bubble-tail",
    "moves-warm-glow",
    "moves-ember-glow",
    "multiplier-ring",
    "multiplier-ring-fill",
    "counter-ring",
    "tick",
    "hand-pointer",
    "icon-key",
    "lesson-slide",
    "lesson-clear",
    "lesson-next-row",
    "lesson-top",
    "lesson-stars",
    "lesson-charge",
    "lesson-wave",
    "lesson-hammer",
    "lesson-totem",
    "lesson-reroll",
    "lesson-guardian",
    "lesson-daily",
];

pub fn ladder_tiers() -> u8 {
    zkube_core::ladder_tier_for_points(u64::MAX) + 1
}

pub const LIT_SUFFIX: &str = "-selected";
pub fn lit_icons() -> Vec<String> {
    UI_FIXED_SLOTS
        .iter()
        .filter(|slot| slot.starts_with("icon-"))
        .map(|slot| format!("{slot}{LIT_SUFFIX}"))
        .collect()
}
pub const DETAIL_ICONS: [&str; 13] = [
    "icon-board-full",
    "icon-campaign",
    "icon-clock",
    "icon-flag",
    "icon-hourglass",
    "icon-hourglass-empty",
    "icon-map",
    "icon-totem",
    "icon-totem-empty",
    "icon-wave",
    "icon-wave-empty",
    "icon-device",
    "icon-wallet",
];

pub fn ui_slots() -> Vec<String> {
    let mut slots: Vec<String> = UI_STRETCH_SLOTS
        .iter()
        .chain(&UI_FIXED_SLOTS)
        .map(|s| (*s).to_owned())
        .collect();
    slots.extend(lit_icons());
    slots.extend(super::pictograms::slots());
    for tier in 0..ladder_tiers() {
        slots.push(format!("ladder-border-{tier}"));
        slots.push(format!("ladder-badge-{tier}"));
    }
    slots
}

pub const BLOCK_WIDTHS: u8 = 4;

pub const TOKENS: [&str; 10] = [
    "text",
    "text-muted",
    "text-on-primary",
    "text-on-secondary",
    "accent",
    "positive",
    "negative",
    "score",
    "objective",
    "scrim",
];

pub const REALM_TOKENS: [&str; 6] = [
    "block-tint-1",
    "block-tint-2",
    "block-tint-3",
    "block-tint-4",
    "light-key",
    "light-glow",
];

pub const REALM_PAINTINGS: [&str; 2] = ["background", "map"];

pub const REALM_STRETCH_SLOTS: [&str; 1] = ["ledge"];

pub const REALM_NODE_SLOTS: [&str; 7] = [
    "map-node-locked",
    "map-node-open",
    "map-node-current",
    "map-node-done-1",
    "map-node-done-2",
    "map-node-done-3",
    "map-node-guardian",
];

pub const REALM_WORDMARK_SLOTS: [&str; 2] = ["wordmark-realms", "wordmark-arena"];

pub fn realm_slots() -> Vec<String> {
    let mut slots: Vec<String> = ["background", "map", "mote"]
        .into_iter()
        .chain(REALM_STRETCH_SLOTS)
        .chain(REALM_NODE_SLOTS)
        .chain(REALM_WORDMARK_SLOTS)
        .map(str::to_owned)
        .collect();
    slots.extend((1..=BLOCK_WIDTHS).map(|width| format!("block-{width}")));
    slots
}

type Colours = std::collections::BTreeMap<String, String>;

#[derive(Deserialize)]
#[serde(rename_all = "camelCase", deny_unknown_fields)]
struct SkinSource {
    name: String,
    tokens: Colours,
    borders: std::collections::BTreeMap<String, [u16; 4]>,
    light: std::collections::BTreeMap<String, RealmLight>,
}

#[derive(Deserialize)]
#[serde(rename_all = "camelCase", deny_unknown_fields)]
struct RealmLight {
    source: [f64; 2],
    shafts: u8,
    mote_dp: f64,
    mote_drift: i8,
}

fn realm_light(light: &RealmLight, owner: &str) -> Result<Value, String> {
    let inside = |v: f64| (0.0..=1.0).contains(&v);
    if !light.source.iter().all(|v| inside(*v))
        || light.shafts > 2
        || !(2.0..=48.0).contains(&light.mote_dp)
        || light.mote_drift.abs() != 1
    {
        return Err(format!(
            "{owner} light needs a source inside its painting, at most two shafts, a mote of 2-48 dp and a drift of 1 or -1"
        ));
    }
    Ok(
        json!({"source": light.source, "shafts": light.shafts, "moteDp": light.mote_dp,
        "moteDrift": light.mote_drift}),
    )
}

fn read_json<T: serde::de::DeserializeOwned>(path: &Path) -> Result<T, String> {
    serde_json::from_str(
        &fs::read_to_string(path)
            .map_err(|error| format!("cannot read {}: {error}", path.display()))?,
    )
    .map_err(|error| format!("invalid {}: {error}", path.display()))
}

fn colours(source: &Colours, names: &[&str], owner: &str) -> Result<Vec<Value>, String> {
    let present: BTreeSet<&str> = source.keys().map(String::as_str).collect();
    if present != names.iter().copied().collect() {
        return Err(format!("{owner} must define exactly the tokens {names:?}"));
    }
    names
        .iter()
        .map(|name| Ok(json!({"name": name, "value": rgba(&source[*name])?})))
        .collect()
}

fn rgba(hex: &str) -> Result<Value, String> {
    let digits = hex
        .strip_prefix('#')
        .filter(|d| d.len() == 6 || d.len() == 8);
    let digits =
        digits.ok_or_else(|| format!("token colour {hex} must be #RRGGBB or #RRGGBBAA"))?;
    let channel = |at: usize| {
        u8::from_str_radix(&digits[at..at + 2], 16)
            .map(|v| f64::from(v) / 255.0)
            .map_err(|_| format!("token colour {hex} is not hexadecimal"))
    };
    let alpha = if digits.len() == 8 { channel(6)? } else { 1.0 };
    Ok(json!([channel(0)?, channel(2)?, channel(4)?, alpha]))
}

pub fn slot_file(slot: &str) -> String {
    let extension = if REALM_PAINTINGS.contains(&slot) {
        "jpg"
    } else {
        "png"
    };
    format!("{slot}.{extension}")
}

fn exact_slots<'a>(
    dir: &Path,
    slots: impl IntoIterator<Item = &'a str>,
    data: Option<&str>,
) -> Result<(), String> {
    let entries =
        fs::read_dir(dir).map_err(|error| format!("cannot read {}: {error}", dir.display()))?;
    let mut present = BTreeSet::new();
    for entry in entries {
        present.insert(
            entry
                .map_err(|error| error.to_string())?
                .file_name()
                .to_string_lossy()
                .into_owned(),
        );
    }
    let mut expected: BTreeSet<String> = data.into_iter().map(str::to_owned).collect();
    for slot in slots {
        let file = slot_file(slot);
        if !present.contains(&file) {
            return Err(format!("{} is missing slot {slot} ({file})", dir.display()));
        }
        expected.insert(file);
    }
    if let Some(extra) = present.difference(&expected).next() {
        return Err(format!("{} holds unknown file {extra}", dir.display()));
    }
    Ok(())
}

fn skin(root: &Path, id: &str, realm_count: usize) -> Result<Value, String> {
    let base = root.join("assets/skins").join(id);
    let source: SkinSource = read_json(&base.join("skin.json"))?;
    let tokens = colours(&source.tokens, &TOKENS, &format!("skin {id}"))?;
    let stretched: BTreeSet<&str> = UI_STRETCH_SLOTS
        .into_iter()
        .chain(REALM_STRETCH_SLOTS)
        .collect();
    let border_names: BTreeSet<&str> = source.borders.keys().map(String::as_str).collect();
    if border_names != stretched {
        return Err(format!(
            "skin {id} must give a border for exactly the stretched slots {stretched:?}"
        ));
    }
    exact_slots(
        &base.join("ui"),
        ui_slots().iter().map(String::as_str),
        None,
    )?;
    let lit: BTreeSet<String> = (1..=realm_count).map(|r| r.to_string()).collect();
    if source.light.keys().cloned().collect::<BTreeSet<_>>() != lit {
        return Err(format!(
            "skin {id} must light exactly realms 1 to {realm_count}"
        ));
    }
    let mut realms = vec![];
    for realm_id in 1..=realm_count {
        let dir = base.join(format!("realm-{realm_id}"));
        exact_slots(
            &dir,
            realm_slots().iter().map(String::as_str),
            Some("tokens.json"),
        )?;
        let realm_tokens = colours(
            &read_json(&dir.join("tokens.json"))?,
            &REALM_TOKENS,
            &dir.join("tokens.json").display().to_string(),
        )?;
        let images: Map<String, Value> = realm_slots()
            .into_iter()
            .map(|slot| {
                let file = json!(format!(
                    "/assets/skins/{id}/realm-{realm_id}/{}",
                    slot_file(&slot)
                ));
                (slot, file)
            })
            .collect();
        let borders: Map<String, Value> = REALM_STRETCH_SLOTS
            .iter()
            .map(|slot| ((*slot).to_owned(), json!(source.borders[*slot])))
            .collect();
        let light = realm_light(
            &source.light[&realm_id.to_string()],
            &format!("skin {id} realm {realm_id}"),
        )?;
        realms.push(
            json!({"realmId": realm_id, "images": images, "borders": borders,
            "tokens": realm_tokens, "light": light}),
        );
    }
    let ui_slots: Vec<Value> = ui_slots()
        .iter()
        .map(|slot| {
            json!({"slot": slot, "image": format!("/assets/skins/{id}/ui/{slot}.png"),
                "border": source.borders.get(slot).copied().unwrap_or([0; 4])})
        })
        .collect();
    Ok(json!({"id": id, "name": source.name, "tokens": tokens, "ui": ui_slots, "realms": realms,
        "litSuffix": LIT_SUFFIX, "detailIcons": DETAIL_ICONS}))
}

pub fn render(root: &Path, authored: &Value, realm_count: usize) -> Result<Value, String> {
    let ids = authored["skins"]
        .as_array()
        .ok_or("assets/catalog.json must list its skins")?;
    let mut seen = BTreeSet::new();
    let mut skins = vec![];
    for id in ids {
        let id = id.as_str().ok_or("skin ids are strings")?;
        if id.is_empty()
            || !id.bytes().all(|b| b.is_ascii_lowercase() || b == b'-')
            || !seen.insert(id)
        {
            return Err(format!(
                "skin id {id:?} must be unique lowercase letters and hyphens"
            ));
        }
        skins.push(skin(root, id, realm_count)?);
    }
    if skins.is_empty() {
        return Err("assets/catalog.json must list at least one skin".into());
    }
    Ok(Value::Array(skins))
}

fn pascal(name: &str) -> String {
    name.split('-')
        .map(|part| {
            let mut chars = part.chars();
            chars.next().map_or_else(String::new, |first| {
                first.to_ascii_uppercase().to_string() + chars.as_str()
            })
        })
        .collect()
}

pub fn csharp() -> String {
    let mut out = String::from(
        "\
         namespace ZKube.Core.Generated\n{\n    public static class SkinSlots\n    {\n",
    );
    for slot in ui_slots() {
        let _ = writeln!(
            out,
            "        public const string {} = \"{slot}\";",
            pascal(&slot)
        );
    }
    for slot in realm_slots()
        .iter()
        .filter(|slot| !slot.starts_with("block-"))
    {
        let _ = writeln!(
            out,
            "        public const string {} = \"{slot}\";",
            pascal(slot)
        );
    }
    let tiers = ladder_tiers();
    let _ = write!(
        out,
        "        public const int BlockWidths = {BLOCK_WIDTHS};\n\
         \x20       public static string Block(int width) => \"block-\" + width;\n\
         \x20       public static string OnLit(string icon) => icon + \"{LIT_SUFFIX}\";\n\
         \x20       public const int LadderTiers = {tiers};\n\
         \x20       public static string LadderBorder(int tier) => \"ladder-border-\" + tier;\n\
         \x20       public static string LadderBadge(int tier) => \"ladder-badge-\" + tier;\n    }}\n\n\
         \x20   public static class SkinTokens\n    {{\n"
    );
    for token in TOKENS.iter().chain(&REALM_TOKENS) {
        let _ = writeln!(
            out,
            "        public const string {} = \"{token}\";",
            pascal(token)
        );
    }
    out += "        public static string BlockTint(int width) => \"block-tint-\" + width;\n    }\n\n\
            \x20   public static class SoundCues\n    {\n";
    for (cue, clip) in super::art_catalog::SOUND_CUES {
        let _ = writeln!(out, "        public const string {cue} = \"{clip}\";");
    }
    out += "    }\n}\n";
    out
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn every_icon_has_its_lit_picture_and_every_detail_icon_is_an_icon() {
        let slots = ui_slots();
        for icon in UI_FIXED_SLOTS.iter().filter(|slot| slot.starts_with("icon-")) {
            assert!(slots.contains(&format!("{icon}{LIT_SUFFIX}")), "{icon}");
        }
        for icon in DETAIL_ICONS {
            assert!(UI_FIXED_SLOTS.contains(&icon), "{icon}");
        }
    }

    fn fixture(name: &str) -> std::path::PathBuf {
        let root = std::env::temp_dir().join(format!("zkube-skins-{name}-{}", std::process::id()));
        let _ = fs::remove_dir_all(&root);
        let base = root.join("assets/skins/test");
        let write = |dir: &Path, slot: &str| {
            fs::create_dir_all(dir).unwrap();
            fs::write(dir.join(slot_file(slot)), b"image").unwrap();
        };
        for slot in ui_slots() {
            write(&base.join("ui"), &slot);
        }
        for realm in 1..=2 {
            let dir = base.join(format!("realm-{realm}"));
            for slot in realm_slots() {
                write(&dir, &slot);
            }
            let tokens: Map<String, Value> = REALM_TOKENS
                .iter()
                .map(|t| ((*t).to_owned(), json!(format!("#0{realm}0000"))))
                .collect();
            fs::write(dir.join("tokens.json"), Value::Object(tokens).to_string()).unwrap();
        }
        let tokens: Map<String, Value> = TOKENS
            .iter()
            .map(|t| ((*t).to_owned(), json!("#102030")))
            .collect();
        let borders: Map<String, Value> = UI_STRETCH_SLOTS
            .iter()
            .chain(&REALM_STRETCH_SLOTS)
            .map(|s| ((*s).to_owned(), json!([8, 8, 8, 8])))
            .collect();
        let light: Map<String, Value> = (1..=2)
            .map(|r| {
                (
                    r.to_string(),
                    json!({"source": [0.5, 0.05], "shafts": 0, "moteDp": 12, "moteDrift": 1}),
                )
            })
            .collect();
        fs::write(
            base.join("skin.json"),
            json!({"name": "Test", "tokens": tokens, "borders": borders, "light": light})
                .to_string(),
        )
        .unwrap();
        root
    }

    fn listed() -> Value {
        json!({"skins": ["test"]})
    }

    #[test]
    fn every_skin_fills_every_ui_and_realm_slot() {
        let root = fixture("complete");
        let skins = render(&root, &listed(), 2).unwrap();
        assert_eq!(skins[0]["realms"].as_array().unwrap().len(), 2);
        assert_eq!(
            skins[0]["ui"].as_array().unwrap().len(),
            UI_STRETCH_SLOTS.len()
                + UI_FIXED_SLOTS.len()
                + lit_icons().len()
                + super::super::pictograms::slots().len()
                + 2 * usize::from(ladder_tiers())
        );
        let pictogram = root.join("assets/skins/test/ui/goal-streak.png");
        fs::remove_file(&pictogram).unwrap();
        let error = render(&root, &listed(), 2).unwrap_err();
        assert!(error.contains("missing slot goal-streak"), "{error}");
        fs::write(&pictogram, b"image").unwrap();
        let top = format!("ladder-border-{}", ladder_tiers() - 1);
        let path = root.join("assets/skins/test/ui").join(slot_file(&top));
        fs::remove_file(&path).unwrap();
        let error = render(&root, &listed(), 2).unwrap_err();
        assert!(error.contains(&format!("missing slot {top}")), "{error}");
        fs::write(&path, b"image").unwrap();
        let realm = &skins[0]["realms"][1];
        assert_eq!(
            realm["images"]["ledge"],
            "/assets/skins/test/realm-2/ledge.png"
        );
        assert_eq!(realm["borders"]["ledge"], json!([8, 8, 8, 8]));

        assert_eq!(realm["images"]["map"], "/assets/skins/test/realm-2/map.jpg");
        for slot in ["block-3", "map", "ledge"] {
            let path = root.join("assets/skins/test/realm-2").join(slot_file(slot));
            fs::remove_file(&path).unwrap();
            let error = render(&root, &listed(), 2).unwrap_err();
            assert!(error.contains(&format!("missing slot {slot}")), "{error}");
            fs::write(&path, b"image").unwrap();
        }
        fs::write(root.join("assets/skins/test/ui/unused.png"), b"png").unwrap();
        let error = render(&root, &listed(), 2).unwrap_err();
        assert!(error.contains("unknown file unused.png"), "{error}");
        fs::remove_file(root.join("assets/skins/test/ui/unused.png")).unwrap();
        let _ = fs::remove_dir_all(root);
    }

    #[test]
    fn paintings_are_jpeg_and_everything_with_alpha_is_png() {
        for slot in REALM_PAINTINGS {
            assert_eq!(slot_file(slot), format!("{slot}.jpg"));
        }
        for slot in realm_slots()
            .into_iter()
            .filter(|slot| !REALM_PAINTINGS.contains(&slot.as_str()))
            .chain(ui_slots())
        {
            assert_eq!(slot_file(&slot), format!("{slot}.png"));
        }
        let root = fixture("extensions");
        let realm = root.join("assets/skins/test/realm-1");
        fs::rename(realm.join("map.jpg"), realm.join("map.png")).unwrap();
        let error = render(&root, &listed(), 2).unwrap_err();
        assert!(error.contains("missing slot map (map.jpg)"), "{error}");
        fs::rename(realm.join("map.png"), realm.join("map.jpg")).unwrap();
        fs::rename(realm.join("ledge.png"), realm.join("ledge.jpg")).unwrap();
        let error = render(&root, &listed(), 2).unwrap_err();
        assert!(error.contains("missing slot ledge (ledge.png)"), "{error}");
        let error = render(&root, &json!({"skins": []}), 2).unwrap_err();
        assert!(error.contains("at least one skin"), "{error}");
        let _ = fs::remove_dir_all(root);
    }

    #[test]
    fn the_cleared_tiers_are_three_pictures_in_every_realm() {
        let skin = Path::new(env!("CARGO_MANIFEST_DIR")).join("../../assets/skins/lumen");
        for realm in 1..=10 {
            let tier = |stars: u8| {
                fs::read(skin.join(format!("realm-{realm}/map-node-done-{stars}.png"))).unwrap()
            };
            let (bronze, silver, gold) = (tier(1), tier(2), tier(3));
            assert!(
                bronze != silver && silver != gold && bronze != gold,
                "realm {realm} tells its cleared tiers apart"
            );
        }
    }

    #[test]
    fn every_realm_declares_its_own_block_tints_and_light() {
        let root = fixture("realm-tokens");
        let skins = render(&root, &listed(), 2).unwrap();
        let tokens = |realm: usize| skins[0]["realms"][realm]["tokens"].clone();
        let first = tokens(0);
        let names: Vec<&str> = first
            .as_array()
            .unwrap()
            .iter()
            .map(|token| token["name"].as_str().unwrap())
            .collect();
        assert_eq!(names, REALM_TOKENS);
        assert_ne!(tokens(0), tokens(1), "Realm tokens are each realm's own");
        assert!(
            skins[0]["tokens"]
                .as_array()
                .unwrap()
                .iter()
                .all(|token| !REALM_TOKENS.contains(&token["name"].as_str().unwrap())),
            "Realm tokens are not skin-wide"
        );

        let path = root.join("assets/skins/test/realm-2/tokens.json");
        let mut source: Value = serde_json::from_str(&fs::read_to_string(&path).unwrap()).unwrap();
        source.as_object_mut().unwrap().remove("light-glow");
        fs::write(&path, source.to_string()).unwrap();
        let error = render(&root, &listed(), 2).unwrap_err();
        assert!(
            error.contains("realm-2") && error.contains("exactly the tokens"),
            "{error}"
        );
        fs::remove_file(&path).unwrap();
        let error = render(&root, &listed(), 2).unwrap_err();
        assert!(
            error.contains("cannot read") && error.contains("tokens.json"),
            "{error}"
        );
        let _ = fs::remove_dir_all(root);
    }

    #[test]
    fn every_realm_places_its_key_light_shafts_and_motes() {
        let root = fixture("light");
        let skins = render(&root, &listed(), 2).unwrap();
        assert_eq!(
            skins[0]["realms"][1]["light"],
            json!({"source": [0.5, 0.05], "shafts": 0, "moteDp": 12.0, "moteDrift": 1})
        );
        let path = root.join("assets/skins/test/skin.json");
        let good: Value = serde_json::from_str(&fs::read_to_string(&path).unwrap()).unwrap();
        for (field, value) in [
            ("source", json!([1.2, 0.0])),
            ("shafts", json!(3)),
            ("moteDp", json!(0.5)),
            ("moteDrift", json!(0)),
        ] {
            let mut bad = good.clone();
            bad["light"]["2"][field] = value;
            fs::write(&path, bad.to_string()).unwrap();
            assert!(
                render(&root, &listed(), 2)
                    .unwrap_err()
                    .contains("realm 2 light"),
                "{field}"
            );
        }
        let mut missing = good.clone();
        missing["light"].as_object_mut().unwrap().remove("2");
        fs::write(&path, missing.to_string()).unwrap();
        assert!(
            render(&root, &listed(), 2)
                .unwrap_err()
                .contains("light exactly realms")
        );
        let _ = fs::remove_dir_all(root);
    }

    #[test]
    fn generated_csharp_names_cover_every_slot_and_token() {
        let source = csharp();
        for name in ui_slots()
            .iter()
            .map(String::as_str)
            .chain(TOKENS)
            .chain(REALM_TOKENS)
        {
            assert!(source.contains(&format!("= \"{name}\";")), "{name}");
        }
        assert!(source.contains(&format!("LadderTiers = {};", ladder_tiers())));
        assert_eq!(
            ladder_tiers(),
            5,
            "The ladder has five tiers of border and badge"
        );
        for slot in realm_slots()
            .iter()
            .filter(|slot| !slot.starts_with("block-"))
        {
            assert!(source.contains(&format!("= \"{slot}\";")), "{slot}");
        }
        assert!(source.contains("ButtonPrimaryPressed = \"button-primary-pressed\""));
        assert!(source.contains("TextOnPrimary = \"text-on-primary\""));
        assert!(!source.contains("hud-background"));
        for width in 1..=BLOCK_WIDTHS {
            assert!(
                REALM_TOKENS.contains(&format!("block-tint-{width}").as_str()),
                "{width}"
            );
        }
    }

    #[test]
    fn skins_declare_exact_tokens_and_stretch_borders() {
        let root = fixture("tokens");
        let path = root.join("assets/skins/test/skin.json");
        let mut source: Value = serde_json::from_str(&fs::read_to_string(&path).unwrap()).unwrap();
        source["tokens"].as_object_mut().unwrap().remove("scrim");
        fs::write(&path, source.to_string()).unwrap();
        assert!(
            render(&root, &listed(), 2)
                .unwrap_err()
                .contains("exactly the tokens")
        );

        source["tokens"]["scrim"] = json!("#00000080");
        source["tokens"]["block-tint-1"] = json!("#00000080");
        fs::write(&path, source.to_string()).unwrap();
        assert!(
            render(&root, &listed(), 2)
                .unwrap_err()
                .contains("exactly the tokens"),
            "Block tints belong to realms"
        );

        source["tokens"]
            .as_object_mut()
            .unwrap()
            .remove("block-tint-1");
        for (slot, border) in [("grid-cell", json!([1, 1, 1, 1])), ("ledge", Value::Null)] {
            let mut changed = source.clone();
            if border.is_null() {
                changed["borders"].as_object_mut().unwrap().remove(slot);
            } else {
                changed["borders"][slot] = border;
            }
            fs::write(&path, changed.to_string()).unwrap();
            assert!(
                render(&root, &listed(), 2)
                    .unwrap_err()
                    .contains("stretched slots"),
                "{slot}"
            );
        }
        let _ = fs::remove_dir_all(root);
    }
}

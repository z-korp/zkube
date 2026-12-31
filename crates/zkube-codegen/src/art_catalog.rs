use std::path::Path;

use serde_json::{Value, json};

use super::{CampaignCatalog, words::Words};

fn channels(hex: &str) -> [u32; 3] {
    [1, 3, 5].map(|offset| {
        u32::from_str_radix(&hex[offset..offset + 2], 16).expect("authored hex color")
    })
}

fn mix(hex: &str, target: u32, percent: u32) -> String {
    let [r, g, b] = channels(hex).map(|v| (v * (100 - percent) + target * percent + 50) / 100);
    format!("#{r:02x}{g:02x}{b:02x}")
}

fn rgba(hex: &str) -> Value {
    let [r, g, b] = channels(hex).map(|v| f64::from(v) / 255.0);
    json!([r, g, b, 1])
}

pub const GUARDIAN_FRAMES: [&str; 10] = [
    "idle",
    "blink",
    "talk-mid",
    "talk-open",
    "greeting",
    "satisfied",
    "surprised",
    "celebrate",
    "defeated",
    "portrait",
];

pub const GUARDIAN_LINES: [&str; 10] = [
    "greeting",
    "daily_greeting",
    "trial_intro",
    "respect",
    "one_star",
    "two_star",
    "three_star",
    "incomplete",
    "defeat",
    "new_best",
];

fn realm_words(words: &Words, realm: u64) -> Value {
    json!({
        "realm": words.row(&format!("realm.{realm}.name")),
        "name": words.row(&format!("guardian.{realm}.name")),
        "title": words.row(&format!("guardian.{realm}.title")),
        "lines": GUARDIAN_LINES.iter().map(|line|
            words.row(&format!("guardian.{realm}.{line}"))).collect::<Vec<_>>(),
    })
}

#[derive(serde::Deserialize)]
struct GuardianContact {
    canvas_px: [u32; 2],
    frame_names: Vec<String>,
    representation: String,
    paws: String,
    rail_y_px: u32,
    rail_front_y_px: u32,
    top_y_px: u32,
    face_rect_px: [u32; 4],
    eyes_rect_px: [u32; 4],
    mouth_px: [u32; 2],
    paw_anchor_rects: Vec<PawAnchor>,
}

#[derive(serde::Deserialize)]
struct PawAnchor {
    rect_px: [u32; 4],
}

fn guardian_contact(root: &Path, id: &str) -> Result<Value, String> {
    let path = root.join(format!("assets/{id}/boss/contact.json"));
    let text = std::fs::read_to_string(&path)
        .map_err(|error| format!("cannot read {}: {error}", path.display()))?;
    let contact: GuardianContact = serde_json::from_str(&text)
        .map_err(|error| format!("invalid {}: {error}", path.display()))?;
    let [width, height] = contact.canvas_px;
    if width != height
        || contact.representation != "full-frame-behind-rail"
        || contact.paws != "paws.png"
        || contact.frame_names != GUARDIAN_FRAMES
        || !(contact.top_y_px < contact.rail_y_px
            && 0 < contact.rail_y_px
            && contact.rail_y_px <= contact.rail_front_y_px
            && contact.rail_front_y_px < height)
    {
        return Err(format!(
            "{} must describe full frames {GUARDIAN_FRAMES:?} over a square canvas, with paws.png, a rail inside it and a head top above the rail",
            path.display()
        ));
    }
    let [x, y, face_width, face_height] = contact.face_rect_px;
    if face_width == 0 || face_height == 0 || x + face_width > width || y + face_height > height {
        return Err(format!(
            "{} must place face_rect_px inside its canvas",
            path.display()
        ));
    }
    let [eyes_x, eyes_y, eyes_width, eyes_height] = contact.eyes_rect_px;
    let [mouth_x, mouth_y] = contact.mouth_px;
    if eyes_width == 0
        || eyes_height == 0
        || eyes_x < x
        || eyes_y < y
        || eyes_x + eyes_width > x + face_width
        || eyes_y + eyes_height > y + face_height
        || mouth_x < x
        || mouth_x >= x + face_width
        || mouth_y < eyes_y + eyes_height
        || mouth_y >= y + face_height
    {
        return Err(format!(
            "{} must place eyes_rect_px inside face_rect_px and mouth_px inside it below the eyes",
            path.display()
        ));
    }
    let paws = contact
        .paw_anchor_rects
        .iter()
        .map(|paw| (paw.rect_px[1] + paw.rect_px[3]).min(height))
        .max()
        .unwrap_or(0);
    if paws <= contact.rail_front_y_px
        || contact
            .paw_anchor_rects
            .iter()
            .any(|paw| paw.rect_px[2] == 0 || paw.rect_px[0] + paw.rect_px[2] > width)
    {
        return Err(format!(
            "{} must place paw_anchor_rects inside its canvas, reaching below the rail",
            path.display()
        ));
    }
    let fraction = |y: u32| f64::from(y) / f64::from(height);
    Ok(json!({"railY": fraction(contact.rail_y_px), "railFrontY": fraction(contact.rail_front_y_px),
        "topY": fraction(contact.top_y_px), "pawsY": fraction(paws),
        "face": [fraction(x), fraction(y), fraction(face_width), fraction(face_height)],
        "eyes": [fraction(eyes_x), fraction(eyes_y), fraction(eyes_width), fraction(eyes_height)],
        "mouth": [fraction(mouth_x), fraction(mouth_y)]}))
}

fn theme(source: &Value, root: &Path, words: &Words) -> Result<Value, String> {
    let realm = source["realmId"].as_u64().expect("realm id");
    let id = format!("theme-{realm}");
    let color = |key: &str| source[key].as_str().expect("authored color");
    let bg = color("background");
    let accent = color("accent");
    let mut swatches = vec![];
    for (name, value) in [
        ("background", bg.to_owned()),
        ("backgroundGradientStart", mix(bg, 255, 6)),
        ("backgroundGradientEnd", mix(bg, 0, 12)),
        ("gridLines", mix(accent, 0, 25)),
        ("gridBg", mix(bg, 255, 4)),
        ("gridCellAlt", mix(bg, 255, 7)),
        ("frameBorder", accent.to_owned()),
        ("hudBar", mix(bg, 0, 20)),
        ("hudBarBorder", mix(accent, 0, 35)),
        ("actionBarBg", mix(bg, 0, 20)),
        ("dangerZone", "#ff4444".to_owned()),
        ("accent", accent.to_owned()),
        ("accent2", color("accent2").to_owned()),
        ("text", "#ffffff".to_owned()),
    ] {
        swatches.push(json!({"name": name, "value": rgba(&value)}));
    }
    for (name, alpha) in [("textMuted", 0.5), ("surface", 0.04), ("border", 0.08)] {
        swatches.push(json!({"name": name, "value": [1, 1, 1, alpha]}));
    }
    let mut images = serde_json::Map::new();
    images.insert(
        "background".into(),
        json!(format!("/assets/{id}/background.png")),
    );
    for frame in GUARDIAN_FRAMES.iter().chain(&["paws"]) {
        images.insert(
            format!("guardian-{frame}"),
            json!(format!("/assets/{id}/boss/{frame}.png")),
        );
    }
    let music: serde_json::Map<String, Value> = ["level", "boss"]
        .into_iter()
        .map(|kind| {
            (
                kind.into(),
                json!(format!("/assets/{id}/sounds/musics/{kind}.mp3")),
            )
        })
        .collect();
    let guardian = guardian_contact(root, &id)?;
    Ok(json!({
        "id": id, "realmId": realm,
        "words": realm_words(words, realm),
        "guardianPortrait": format!("/assets/{id}/boss/portrait.png"), "guardian": guardian,
        "campaignPath": source["campaignPath"], "rgba": swatches, "images": images, "music": music,
        "map": {
            "pathStyle": source["pathStyle"], "lockedDash": source["lockedDash"],
            "strokeWidth": source["strokeWidth"], "lockedStrokeWidth": source["lockedStrokeWidth"],
            "clearedRgba": rgba(accent), "activeRgba": rgba(color("accent2")),
            "lockedRgba": rgba(&mix(bg, 0, 45)),
        },
    }))
}

fn guardian([bonus, trigger, threshold, _]: [u16; 4], words: &mut Words) -> Value {
    let key = match trigger {
        1 => "rule.lines_at_least",
        2 => "rule.every_lines",
        4 => "rule.lines_exactly",
        6 => "rule.all_sizes",
        7 => "rule.every_combos",
        8 => "rule.blocks_at_least",
        9 => "rule.streak",
        _ => unreachable!("validated guardian"),
    };
    let n = u64::from(threshold);
    let description = words.each(|language| language.fill(key, n, &[]));
    let sentence = words.each(|language| {
        let earned = language.plain(&format!("bonus.{bonus}.a"));
        language.fill(&format!("{key}.sentence"), n, &[("bonus", earned)])
    });
    let rows = json!({
        "name": words.row(&format!("bonus.{bonus}.name")),
        "effect": words.row(&format!("bonus.{bonus}.effect")),
        "description": words.add(description),
        "sentence": words.add(sentence),
    });
    let bonus_kind = zkube_core::Bonus::from_tag(u8::try_from(bonus).unwrap()).unwrap();
    let goal = super::pictograms::trigger_goal(u8::try_from(trigger).unwrap(), threshold)
        .expect("validated guardian");
    let pictogram = super::pictograms::pictogram(goal.kind, goal.value, bonus_kind);
    let chip = super::pictograms::chip(goal.kind, goal.value, goal.required_count);
    json!({"bonus": bonus, "trigger": trigger, "threshold": threshold,
        "pictogram": pictogram, "chip": chip, "words": rows})
}

fn objective(theme: &zkube_core::DailyTheme, captions: &[Value]) -> Value {
    let caption = captions
        .iter()
        .find(|entry| {
            entry["kind"] == theme.kind.tag() && entry["value"] == theme.value && entry["count"] == 0
        })
        .expect("every Daily objective has its caption");
    json!({"kind": theme.kind.tag(), "value": theme.value, "words": caption["words"]})
}

pub const SOUND_CUES: [(&str, &str); 9] = [
    ("Move", "swipe"),
    ("LineBreak", "explode"),
    ("Bonus", "bonus-activate"),
    ("Star", "star"),
    ("Loss", "over"),
    ("SmallWin", "levelup"),
    ("BigWin", "victory"),
    ("BossIntro", "boss-intro"),
    ("Heartbeat", "heartbeat"),
];

pub fn render(
    catalog: &CampaignCatalog,
    source: &str,
    root: &Path,
    words: &mut Words,
) -> Result<String, String> {
    let authored: Value = serde_json::from_str(source).map_err(|error| error.to_string())?;
    let realms = authored["realms"]
        .as_array()
        .ok_or("Missing authored realms")?;
    if realms.len() != catalog.maps.len() {
        return Err("Art realm count disagrees with catalog".into());
    }
    let effects: serde_json::Map<String, Value> =
        SOUND_CUES
            .into_iter()
            .map(|(_, name)| {
                (
                    name.into(),
                    json!(format!("/assets/common/sounds/effects/{name}.mp3")),
                )
            })
            .collect();
    let captions = super::captions::render(catalog, words)?;
    let rules = catalog
        .maps
        .iter()
        .map(|map| guardian(map.rules, words))
        .collect::<Vec<_>>();
    let output = json!({
        "schema": 1,
        "themes": realms.iter().map(|realm| theme(realm, root, words)).collect::<Result<Vec<_>, _>>()?,
        "dailyThemes": zkube_core::DAILY_THEMES.iter().map(|theme|
            objective(theme, &captions)).collect::<Vec<_>>(),
        "constraintCaptions": captions,
        "guardianRules": rules,
        "wordCount": words.count(),
        "effects": effects,
        "commonImages": {
            "mark": "/assets/common/mark.png",
        },
        "menuMusic": "/assets/common/sounds/musics/menu.mp3",
        "skins": super::skins::render(root, &authored, realms.len())?,
    });
    serde_json::to_string_pretty(&output)
        .map(|value| value + "\n")
        .map_err(|error| error.to_string())
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn every_guardian_says_every_line_and_none_is_empty() {
        let root = Path::new(env!("CARGO_MANIFEST_DIR")).join("../..");
        let words = Words::load(&root).unwrap();
        for realm in 1..=10 {
            let rows = realm_words(&words, realm);
            assert_eq!(rows["lines"].as_array().unwrap().len(), GUARDIAN_LINES.len());
        }
    }

    #[test]
    fn every_daily_objective_uses_its_constraint_caption() {
        let catalog: Value =
            serde_json::from_str(include_str!("../../../assets/theme-catalog.generated.json"))
                .unwrap();
        let themes = catalog["dailyThemes"].as_array().unwrap();
        assert_eq!(themes.len(), zkube_core::DAILY_THEMES.len());
        for theme in themes {
            let caption = catalog["constraintCaptions"]
                .as_array()
                .unwrap()
                .iter()
                .find(|entry| {
                    entry["kind"] == theme["kind"]
                        && entry["value"] == theme["value"]
                        && entry["count"] == 0
                })
                .unwrap();
            assert_eq!(theme["words"], caption["words"], "{theme}");
        }
    }

    #[test]
    fn guardian_contact_names_every_frame_and_a_rail_inside_its_canvas() {
        let root = std::env::temp_dir().join(format!("zkube-guardian-{}", std::process::id()));
        let dir = root.join("assets/theme-1/boss");
        std::fs::create_dir_all(&dir).unwrap();
        let write =
            |contact: Value| std::fs::write(dir.join("contact.json"), contact.to_string()).unwrap();
        let good = json!({"canvas_px": [1536, 1536], "frame_names": GUARDIAN_FRAMES,
            "representation": "full-frame-behind-rail", "paws": "paws.png",
            "rail_y_px": 1280, "rail_front_y_px": 1330, "top_y_px": 144, "hud_width_dp": 168,
            "face_rect_px": [384, 192, 768, 576], "eyes_rect_px": [480, 288, 576, 96],
            "mouth_px": [768, 576],
            "paw_anchor_rects": [{"side": "left", "rect_px": [200, 1270, 400, 170]},
                {"side": "right", "rect_px": [900, 1270, 400, 300]}]});
        write(good.clone());
        let contact = guardian_contact(&root, "theme-1").unwrap();
        assert_eq!(contact["railY"], json!(1280.0 / 1536.0));
        assert_eq!(contact["railFrontY"], json!(1330.0 / 1536.0));
        assert_eq!(contact["topY"], json!(144.0 / 1536.0));
        assert_eq!(contact["face"], json!([0.25, 0.125, 0.5, 0.375]));
        assert_eq!(contact["eyes"], json!([0.3125, 0.1875, 0.375, 0.0625]));
        assert_eq!(contact["mouth"], json!([0.5, 0.375]));
        assert_eq!(contact["pawsY"], json!(1.0));
        for (field, value) in [
            ("frame_names", json!(["idle"])),
            ("canvas_px", json!([1536, 1024])),
            ("rail_y_px", json!(1536)),
            ("top_y_px", json!(1280)),
            ("representation", json!("head-layers")),
            ("face_rect_px", json!([1000, 192, 768, 576])),
            ("face_rect_px", json!([384, 192, 0, 576])),
            ("eyes_rect_px", json!([300, 288, 576, 96])),
            ("mouth_px", json!([1300, 576])),
            ("mouth_px", json!([768, 300])),
            ("paw_anchor_rects", json!([])),
            ("paw_anchor_rects", json!([{"rect_px": [200, 1200, 400, 100]}])),
            ("paw_anchor_rects", json!([{"rect_px": [1300, 1270, 400, 170]}])),
        ] {
            let mut bad = good.clone();
            bad[field] = value;
            write(bad);
            assert!(guardian_contact(&root, "theme-1").is_err(), "{field}");
        }
        let _ = std::fs::remove_dir_all(root);
    }
}

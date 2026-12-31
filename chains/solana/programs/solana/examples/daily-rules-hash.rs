
#[path = "daily_rules/hash.rs"]
mod hash;

fn main() {
    let day: u32 = std::env::args()
        .nth(1)
        .and_then(|day| day.parse().ok())
        .expect("usage: daily-rules-hash <day>");
    let hex: String = hash::prepared(day).iter().map(|byte| format!("{byte:02x}")).collect();
    println!("{hex}");
}

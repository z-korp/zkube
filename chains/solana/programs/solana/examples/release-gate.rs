
#[path = "release_gate/loader.rs"]
mod loader;

fn main() {
    let path = std::env::args().nth(1).expect("usage: release-gate <ELF>");
    let elf = std::fs::read(&path).unwrap_or_else(|error| {
        eprintln!("cannot read {path}: {error}");
        std::process::exit(2);
    });
    match loader::deploy(&elf, false) {
        Ok(()) => println!("the pinned loader deploys {path} with every feature gate off"),
        Err(error) => {
            eprintln!("the pinned loader refuses {path} with every feature gate off: {error}");
            std::process::exit(1);
        }
    }
}

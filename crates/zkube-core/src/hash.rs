use sha2::{Digest, Sha256};

pub trait Sha256Provider {
    fn hashv(parts: &[&[u8]]) -> [u8; 32];
}

#[derive(Clone, Copy, Debug, Default, PartialEq, Eq)]
pub struct SoftwareSha256;

impl Sha256Provider for SoftwareSha256 {
    fn hashv(parts: &[&[u8]]) -> [u8; 32] {
        let mut hasher = Sha256::new();
        for part in parts {
            hasher.update(part);
        }
        hasher.finalize().into()
    }
}

#[cfg(test)]
pub(crate) fn decode_32(value: &str) -> [u8; 32] {
    assert_eq!(value.len(), 64);
    core::array::from_fn(|index| u8::from_str_radix(&value[index * 2..index * 2 + 2], 16).unwrap())
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn hashv_does_not_insert_part_boundaries() {
        assert_eq!(
            SoftwareSha256::hashv(&[b"zkube", b"-world"]),
            SoftwareSha256::hashv(&[b"zkube-world"])
        );
    }
}

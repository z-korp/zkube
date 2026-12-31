
use crate::{Bonus, GRID_CELLS, Row, RunEndReason};

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum PresentationEvent {
    BlockMoved {
        gravity: bool,
        from_row: u8,
        from_column: u8,
        to_row: u8,
        to_column: u8,
        width: u8,
    },
    RowsCleared {
        rows: u16,
    },
    RowInserted {
        row: Row,
    },
    BonusApplied {
        bonus: Bonus,
        removed: [u8; 10],
    },
    BoardReplaced {
        cells: [u8; GRID_CELLS],
    },
    PreviewChanged {
        row: Option<Row>,
    },
    Terminal {
        reason: RunEndReason,
    },
    PerfectClear {
        reroll_granted: bool,
    },
}

pub trait PresentationObserver {
    fn observe(&mut self, event: PresentationEvent);
}

pub struct NoPresentation;

impl PresentationObserver for NoPresentation {
    #[inline]
    fn observe(&mut self, _: PresentationEvent) {}
}

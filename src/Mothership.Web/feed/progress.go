package feed

// Progress tracks whether a replay has reached the offsets that marked the
// end of the log at startup.
type Progress struct {
	// remaining maps each unfinished partition to its end offset, which is
	// the offset of the next record to be written.
	remaining map[int32]int64
}

// NewProgress takes the start and end offset of each partition at startup.
// A partition with no records between them is finished from the start.
func NewProgress(start, end map[int32]int64) *Progress {
	remaining := map[int32]int64{}
	for p, e := range end {
		if e > start[p] {
			remaining[p] = e
		}
	}
	return &Progress{remaining: remaining}
}

// Observe records that the record at offset in partition was handled.
func (p *Progress) Observe(partition int32, offset int64) {
	if end, ok := p.remaining[partition]; ok && offset+1 >= end {
		delete(p.remaining, partition)
	}
}

// Done reports whether every partition has reached its end offset.
func (p *Progress) Done() bool {
	return len(p.remaining) == 0
}

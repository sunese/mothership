package feed

import "testing"

func TestEmptyLogIsDoneAtOnce(t *testing.T) {
	if !NewProgress(map[int32]int64{0: 0}, map[int32]int64{0: 0}).Done() {
		t.Error("Done() = false for an empty partition")
	}
}

func TestPartitionWithNoRetainedRecordsIsDoneAtOnce(t *testing.T) {
	if !NewProgress(map[int32]int64{0: 5}, map[int32]int64{0: 5}).Done() {
		t.Error("Done() = false when start equals end")
	}
}

func TestDoneAfterLastRecordBeforeEnd(t *testing.T) {
	p := NewProgress(map[int32]int64{0: 0}, map[int32]int64{0: 3})

	p.Observe(0, 0)
	p.Observe(0, 1)
	if p.Done() {
		t.Fatal("Done() = true before the last record")
	}
	p.Observe(0, 2)
	if !p.Done() {
		t.Error("Done() = false after the last record")
	}
}

func TestDoneWaitsForEveryPartition(t *testing.T) {
	p := NewProgress(map[int32]int64{0: 0, 1: 0}, map[int32]int64{0: 1, 1: 1})

	p.Observe(0, 0)
	if p.Done() {
		t.Fatal("Done() = true with partition 1 unfinished")
	}
	p.Observe(1, 0)
	if !p.Done() {
		t.Error("Done() = false after both partitions")
	}
}

func TestRecordsAfterEndKeepItDone(t *testing.T) {
	p := NewProgress(map[int32]int64{0: 0}, map[int32]int64{0: 1})

	p.Observe(0, 0)
	p.Observe(0, 1)
	p.Observe(7, 0)
	if !p.Done() {
		t.Error("Done() = false after records past the end")
	}
}

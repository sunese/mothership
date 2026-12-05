// Package feed reads mail.events from the earliest offset into an Inbox and
// keeps following the log.
package feed

import (
	"context"
	"fmt"
	"log"
	"sync/atomic"

	"github.com/twmb/franz-go/pkg/kadm"
	"github.com/twmb/franz-go/pkg/kgo"

	"mothership/web/events"
	"mothership/web/inbox"
)

// Feed applies every record of a topic to an Inbox. Create it with New.
type Feed struct {
	client   *kgo.Client
	inbox    *inbox.Inbox
	progress *Progress
	ready    atomic.Bool
}

// New returns a Feed for a client that consumes events.Topic without a
// consumer group. It reads the topic's current start and end offsets so
// Ready can report when the replay has caught up. It fails if the topic does
// not exist.
func New(ctx context.Context, client *kgo.Client, in *inbox.Inbox) (*Feed, error) {
	adm := kadm.NewClient(client)
	start, err := listOffsets(ctx, adm.ListStartOffsets)
	if err != nil {
		return nil, fmt.Errorf("list start offsets of %s: %w", events.Topic, err)
	}
	end, err := listOffsets(ctx, adm.ListEndOffsets)
	if err != nil {
		return nil, fmt.Errorf("list end offsets of %s: %w", events.Topic, err)
	}

	log.Printf("replaying %s: start offsets %v, end offsets %v", events.Topic, start, end)
	f := &Feed{client: client, inbox: in, progress: NewProgress(start, end)}
	f.ready.Store(f.progress.Done())
	return f, nil
}

func listOffsets(ctx context.Context, list func(context.Context, ...string) (kadm.ListedOffsets, error)) (map[int32]int64, error) {
	listed, err := list(ctx, events.Topic)
	if err != nil {
		return nil, err
	}
	if err := listed.Error(); err != nil {
		return nil, err
	}
	offsets := map[int32]int64{}
	listed.Each(func(o kadm.ListedOffset) {
		offsets[o.Partition] = o.Offset
	})
	return offsets, nil
}

// Ready reports whether every event that existed at startup has been applied.
func (f *Feed) Ready() bool {
	return f.ready.Load()
}

// Run polls the topic and applies each record until ctx is canceled or the
// client is closed. A record that cannot be applied is logged and skipped.
func (f *Feed) Run(ctx context.Context) error {
	for {
		fetches := f.client.PollFetches(ctx)
		if fetches.IsClientClosed() {
			return kgo.ErrClientClosed
		}
		if err := ctx.Err(); err != nil {
			return err
		}
		for _, e := range fetches.Errors() {
			log.Printf("fetch %s/%d: %v", e.Topic, e.Partition, e.Err)
		}

		fetches.EachRecord(f.handle)
		if !f.ready.Load() && f.progress.Done() {
			f.ready.Store(true)
			log.Printf("caught up with %s", events.Topic)
		}
	}
}

func (f *Feed) handle(r *kgo.Record) {
	defer f.progress.Observe(r.Partition, r.Offset)

	eventType, ok := header(r, events.HeaderEventType)
	if !ok {
		log.Printf("skipping %s/%d@%d: no %s header", r.Topic, r.Partition, r.Offset, events.HeaderEventType)
		return
	}
	if err := f.inbox.Apply(eventType, r.Value); err != nil {
		log.Printf("skipping %s/%d@%d: %v", r.Topic, r.Partition, r.Offset, err)
	}
}

func header(r *kgo.Record, key string) (string, bool) {
	for _, h := range r.Headers {
		if h.Key == key {
			return string(h.Value), true
		}
	}
	return "", false
}

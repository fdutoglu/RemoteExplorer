package main

import (
	"bytes"
	"context"
	"io"
	"net/http"
	"net/http/httptest"
	"sync"
	"testing"
	"time"
)

func TestPreviewRangeAndBudget(t *testing.T) {
	data := []byte("0123456789")
	b := &previewBudget{remaining: 5}
	r := &previewReader{bytes.NewReader(data), context.Background(), b}
	w := httptest.NewRecorder()
	req := httptest.NewRequest(http.MethodGet, "/preview", nil)
	req.Header.Set("Range", "bytes=6-8")
	w.Header().Set("Content-Type", "application/octet-stream")
	http.ServeContent(w, req, "test", time.Time{}, r)
	if w.Code != 206 || w.Body.String() != "678" || b.remaining != 2 {
		t.Fatalf("range mismatch: %d %q remaining=%d", w.Code, w.Body.String(), b.remaining)
	}
	if _, err := r.Seek(0, io.SeekStart); err != nil {
		t.Fatal(err)
	}
	got, err := io.ReadAll(r)
	if string(got) != "01" || err == nil {
		t.Fatalf("budget not enforced: %q %v", got, err)
	}
}

type testReadCloser struct{ *bytes.Reader }

func (r testReadCloser) Close() error { return nil }
func TestStreamingIndependentRanges(t *testing.T) {
	data := bytes.Repeat([]byte("0123456789"), 3*1024*1024)
	h := streamHandler("/secret", "movie.mp4", time.Time{}, func() (io.ReadSeekCloser, error) { return testReadCloser{bytes.NewReader(data)}, nil })
	for _, v := range []struct {
		path, span string
		code       int
		want       string
	}{{"/wrong", "bytes=0-2", 404, ""}, {"/secret", "bytes=30000000-30000002", 206, "012"}, {"/secret", "bytes=5-7", 206, "567"}} {
		req := httptest.NewRequest("GET", v.path, nil)
		req.Header.Set("Range", v.span)
		w := httptest.NewRecorder()
		h.ServeHTTP(w, req)
		if w.Code != v.code || (v.want != "" && w.Body.String() != v.want) {
			t.Fatalf("range %s: %d %q", v.span, w.Code, w.Body.String())
		}
	}
}

func TestConcurrentPreviewBudgetAndRanges(t *testing.T) {
	data := bytes.Repeat([]byte("0123456789"), 1024)
	b := &previewBudget{remaining: 8}
	h := previewHandler("/secret", "movie.mkv", time.Time{}, func() (io.ReadSeekCloser, error) { return testReadCloser{bytes.NewReader(data)}, nil }, b)
	var wg sync.WaitGroup
	for _, span := range []string{"bytes=20-23", "bytes=50-53"} {
		wg.Add(1)
		go func(span string) {
			defer wg.Done()
			req := httptest.NewRequest("GET", "/secret", nil)
			req.Header.Set("Range", span)
			w := httptest.NewRecorder()
			h.ServeHTTP(w, req)
			if w.Code != 206 || w.Body.String() != "0123" {
				t.Errorf("range %s: %d %q", span, w.Code, w.Body.String())
			}
		}(span)
	}
	wg.Wait()
	if b.remaining != 0 || b.read != 8 {
		t.Fatalf("budget %d, read %d", b.remaining, b.read)
	}
	w := httptest.NewRecorder()
	h.ServeHTTP(w, httptest.NewRequest("GET", "/secret", nil))
	if w.Code != 416 {
		t.Fatalf("exhausted budget: %d", w.Code)
	}
}

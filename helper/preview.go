package main

import (
	"context"
	"crypto/rand"
	"encoding/hex"
	"errors"
	"fmt"
	"github.com/pkg/sftp"
	"io"
	"net"
	"net/http"
	"os"
	"sync"
	"time"
)

// HTTP range support is provided by the standard library. Only a random loopback URL
// can access this one read-only file; total SFTP traffic is bounded per preview.
// All concurrent requests reserve from one byte budget, but each owns its file
// cursor. An aborted sequential request cannot hold a seek request behind a lock.
type previewBudget struct {
	mu        sync.Mutex
	remaining int64
	read      int64
	profile   bool
}
type previewReader struct {
	f      io.ReadSeeker
	ctx    context.Context
	budget *previewBudget
}

func (r *previewReader) Seek(o int64, w int) (int64, error) {
	if err := r.ctx.Err(); err != nil {
		return 0, err
	}
	return r.f.Seek(o, w)
}
func (r *previewReader) Read(p []byte) (int, error) {
	if err := r.ctx.Err(); err != nil {
		return 0, err
	}
	if len(p) == 0 {
		return 0, nil
	}
	b := r.budget
	b.mu.Lock()
	count := int64(len(p))
	if count > b.remaining {
		count = b.remaining
	}
	if count <= 0 {
		b.mu.Unlock()
		return 0, errors.New("preview byte budget exhausted")
	}
	b.remaining -= count
	b.mu.Unlock()
	n, err := r.f.Read(p[:count])
	b.mu.Lock()
	old := b.read
	b.read += int64(n)
	b.remaining += count - int64(n)
	if b.profile && (old == 0 || old/(1024*1024) != b.read/(1024*1024)) {
		fmt.Fprintf(os.Stderr, "THUMB sftp_bytes=%d\n", b.read)
	}
	b.mu.Unlock()
	return n, err
}
func previewHandler(route, name string, modified time.Time, open func() (io.ReadSeekCloser, error), b *previewBudget) http.Handler {
	slots := make(chan struct{}, 2)
	return http.HandlerFunc(func(w http.ResponseWriter, req *http.Request) {
		if req.URL.Path != route || (req.Method != "GET" && req.Method != "HEAD") {
			http.NotFound(w, req)
			return
		}
		select {
		case slots <- struct{}{}:
			defer func() { <-slots }()
		case <-req.Context().Done():
			return
		}
		b.mu.Lock()
		empty := b.remaining <= 0
		b.mu.Unlock()
		if empty {
			http.Error(w, "preview budget exhausted", http.StatusRequestedRangeNotSatisfiable)
			return
		}
		f, err := open()
		if err != nil {
			http.Error(w, "preview unavailable", http.StatusBadGateway)
			return
		}
		defer f.Close()
		w.Header().Set("Content-Type", "application/octet-stream")
		w.Header().Set("Cache-Control", "no-store")
		http.ServeContent(w, req, name, modified, &previewReader{f, req.Context(), b})
		if b.profile {
			b.mu.Lock()
			fmt.Fprintf(os.Stderr, "THUMB sftp_bytes=%d request_complete\n", b.read)
			b.mu.Unlock()
		}
	})
}
func servePreview(c *sftp.Client, p string, out io.Writer) error {
	info, e := c.Lstat(p)
	if e != nil {
		return e
	}
	if !info.Mode().IsRegular() {
		return errors.New("preview requires regular file")
	}
	listener, e := net.Listen("tcp4", "127.0.0.1:0")
	if e != nil {
		return e
	}
	defer listener.Close()
	var secret [24]byte
	if _, e = rand.Read(secret[:]); e != nil {
		return e
	}
	route := "/" + hex.EncodeToString(secret[:])
	b := &previewBudget{remaining: 24 * 1024 * 1024, profile: os.Getenv("REMOTE_EXPLORER_THUMB_PROFILE") == "1"}
	server := &http.Server{ReadHeaderTimeout: 3 * time.Second, WriteTimeout: 10 * time.Second, MaxHeaderBytes: 8192, Handler: previewHandler(route, info.Name(), info.ModTime(), func() (io.ReadSeekCloser, error) { return c.Open(p) }, b)}
	if _, e = fmt.Fprintf(out, "http://%s%s\n", listener.Addr(), route); e != nil {
		return e
	}
	timer := time.AfterFunc(12*time.Second, func() { _ = server.Close() })
	defer timer.Stop()
	e = server.Serve(listener)
	if errors.Is(e, http.ErrServerClosed) {
		return nil
	}
	return e
}

// Playback has a separate connection and file handle per HTTP request. No cumulative
// thumbnail budget or fixed session deadline; parent owns the process lifetime.
func streamHandler(route string, name string, modified time.Time, open func() (io.ReadSeekCloser, error)) http.Handler {
	slots := make(chan struct{}, 4)
	return http.HandlerFunc(func(w http.ResponseWriter, req *http.Request) {
		if req.URL.Path != route || (req.Method != "GET" && req.Method != "HEAD") {
			http.NotFound(w, req)
			return
		}
		select {
		case slots <- struct{}{}:
			defer func() { <-slots }()
		case <-req.Context().Done():
			return
		}
		f, err := open()
		if err != nil {
			http.Error(w, "stream unavailable", http.StatusBadGateway)
			return
		}
		defer f.Close()
		w.Header().Set("Content-Type", "application/octet-stream")
		w.Header().Set("Cache-Control", "no-store")
		http.ServeContent(w, req, name, modified, f)
	})
}
func serveStream(c *sftp.Client, p string, out io.Writer) error {
	info, err := c.Lstat(p)
	if err != nil {
		return err
	}
	if !info.Mode().IsRegular() {
		return errors.New("stream requires regular file")
	}
	listener, err := net.Listen("tcp4", "127.0.0.1:0")
	if err != nil {
		return err
	}
	defer listener.Close()
	var secret [24]byte
	if _, err = rand.Read(secret[:]); err != nil {
		return err
	}
	route := "/" + hex.EncodeToString(secret[:])
	server := &http.Server{ReadHeaderTimeout: 3 * time.Second, IdleTimeout: 30 * time.Second, MaxHeaderBytes: 8192, Handler: streamHandler(route, info.Name(), info.ModTime(), func() (io.ReadSeekCloser, error) { return c.Open(p) })}
	if _, err = fmt.Fprintf(out, "http://%s%s\n", listener.Addr(), route); err != nil {
		return err
	}
	return server.Serve(listener)
}

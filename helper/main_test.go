package main

import (
	"bytes"
	"encoding/json"
	"net"
	"os"
	"path/filepath"
	"strconv"
	"strings"
	"testing"

	"github.com/pkg/sftp"
)

// Exercise the real SFTP library in-process without touching an external host.
func TestAdapter(t *testing.T) {
	clientConn, serverConn := net.Pipe()
	defer clientConn.Close()
	defer serverConn.Close()
	server, err := sftp.NewServer(serverConn)
	if err != nil {
		t.Fatal(err)
	}
	defer server.Close()
	go func() { _ = server.Serve() }()
	c, err := sftp.NewClientPipe(clientConn, clientConn)
	if err != nil {
		t.Fatal(err)
	}
	defer c.Close()
	root := filepath.ToSlash(t.TempDir())
	dir := root + "/test folder"
	src := dir + "/a ' b.txt"
	dst := dir + "/renamed.txt"
	payload := bytes.Repeat([]byte{0, 1, 2, 255, 10, 13}, 50000)
	invoke := func(op string, paths []string, data []byte) ([]byte, error) {
		var output bytes.Buffer
		err := execute(c, op, paths, bytes.NewReader(data), &output)
		return output.Bytes(), err
	}
	must := func(op string, paths []string, data []byte) []byte {
		t.Helper()
		b, e := invoke(op, paths, data)
		if e != nil {
			t.Fatalf("%s: %v", op, e)
		}
		return b
	}
	must("mkdir", []string{dir}, nil)
	must("write", []string{src}, payload)
	if _, err := invoke("write", []string{src}, []byte("overwrite")); err == nil {
		t.Fatal("exclusive write allowed overwrite")
	}
	if got := must("read", []string{src}, nil); !bytes.Equal(got, payload) {
		t.Fatal("payload mismatch")
	}
	var entries []entry
	if e := json.Unmarshal(must("list", []string{dir}, nil), &entries); e != nil || len(entries) != 1 || entries[0].Name != "a ' b.txt" || entries[0].Size != int64(len(payload)) {
		t.Fatalf("unexpected listing: %+v %v", entries, e)
	}
	// The browser helper resolves the canonical folder and lists it on one channel.
	// Windows in-process SFTP exposes drive-letter paths; real browser targets are POSIX.
	if strings.HasPrefix(dir, "/") {
		var result struct {
			Path    string
			Entries []entry
		}
		expected, err := c.RealPath(dir)
		if err != nil {
			t.Fatal(err)
		}
		if err := json.Unmarshal(must("browse", []string{dir + "/."}, nil), &result); err != nil || result.Path != expected || len(result.Entries) != 1 || result.Entries[0].Path != strings.TrimRight(expected, "/")+"/a ' b.txt" {
			t.Fatalf("unexpected canonical browse: %+v %v", result, err)
		}
	}
	offset := len(payload) / 3
	pos := strconv.Itoa(offset)
	if got := must("read-from", []string{src, pos}, nil); !bytes.Equal(got, payload[offset:]) {
		t.Fatal("offset read mismatch")
	}
	partial := dir + "/partial"
	must("write", []string{partial}, payload[:offset])
	if _, e := invoke("write-from", []string{partial, "1"}, payload[offset:]); e == nil {
		t.Fatal("resume accepted wrong offset")
	}
	must("write-from", []string{partial, pos}, payload[offset:])
	if got := must("read", []string{partial}, nil); !bytes.Equal(got, payload) {
		t.Fatal("resumed payload mismatch")
	}
	must("remove", []string{partial}, nil)
	must("rename", []string{src, dst}, nil)
	must("write", []string{src}, []byte("new"))
	if _, err := invoke("rename", []string{src, dst}, nil); err == nil {
		t.Fatal("rename overwrote destination")
	}
	if got := must("read", []string{dst}, nil); !bytes.Equal(got, payload) {
		t.Fatal("destination changed")
	}
	must("remove", []string{src}, nil)
	must("remove", []string{dst}, nil)
	must("rmdir", []string{dir}, nil)
	if _, err := os.Stat(dir); !os.IsNotExist(err) {
		t.Fatalf("directory not removed: %v", err)
	}
}

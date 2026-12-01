// Local-only adapter. OpenSSH handles authentication, pkg/sftp handles the wire protocol.
package main

import (
	"encoding/json"
	"errors"
	"fmt"
	"io"
	"os"
	"os/exec"
	"strconv"
	"strings"
	"time"
	"unicode/utf8"

	"github.com/pkg/sftp"
)

type entry struct {
	Name, Path      string
	Directory, Link bool
	Size            int64
	Modified        int64
	Mode            *uint32
}

func main() {
	if err := run(os.Args[1:]); err != nil {
		fmt.Fprintln(os.Stderr, err)
		os.Exit(1)
	}
}
func run(args []string) error {
	if len(args) < 4 {
		return errors.New("expected operation, path, ssh executable and arguments")
	}
	op := args[0]
	n := 1
	switch op {
	case "metadata":
		n = 4
	case "rename", "read-from", "write-from":
		n = 2
	case "list", "browse", "realpath", "mkdir", "rmdir", "remove", "read", "write", "preview", "stream":
	default:
		return fmt.Errorf("unknown operation %q", op)
	}
	if len(args) < n+3 {
		return errors.New("missing operation arguments")
	}
	paths := args[1 : n+1]
	ssh := exec.Command(args[n+1], args[n+2:]...)
	ssh.Stderr = os.Stderr
	rd, err := ssh.StdoutPipe()
	if err != nil {
		return err
	}
	wr, err := ssh.StdinPipe()
	if err != nil {
		return err
	}
	if err = ssh.Start(); err != nil {
		return err
	}
	defer func() { _ = wr.Close(); _ = ssh.Process.Kill(); _ = ssh.Wait() }()
	c, err := sftp.NewClientPipe(rd, wr, sftp.UseConcurrentReads(true))
	if err != nil {
		return fmt.Errorf("SFTP handshake: %w", err)
	}
	defer c.Close()
	return execute(c, op, paths, os.Stdin, os.Stdout)
}
func execute(c *sftp.Client, op string, paths []string, in io.Reader, out io.Writer) error {
	p := paths[0]
	emit := func(v any) error { return json.NewEncoder(out).Encode(v) }
	switch op {
	case "realpath":
		v, e := c.RealPath(p)
		if e != nil {
			return e
		}
		if !utf8.ValidString(v) {
			return errors.New("non-UTF-8 remote path")
		}
		return emit(v)
	case "list", "browse":
		if op == "browse" {
			var err error
			p, err = c.RealPath(p)
			if err != nil {
				return err
			}
			if !utf8.ValidString(p) || !strings.HasPrefix(p, "/") || strings.ContainsRune(p, 0) {
				return errors.New("invalid canonical remote path")
			}
		}
		files, e := c.ReadDir(p)
		if e != nil {
			return e
		}
		result := make([]entry, 0, len(files))
		for _, f := range files {
			n := f.Name()
			if n == "." || n == ".." {
				continue
			}
			if !utf8.ValidString(n) || strings.ContainsAny(n, "/\x00") || n == "" {
				return errors.New("unsupported remote filename")
			}
			var mode *uint32
			if f.Mode().IsRegular() || f.IsDir() {
				v := uint32(f.Mode().Perm())
				mode = &v
			}
			result = append(result, entry{n, strings.TrimRight(p, "/") + "/" + n, f.IsDir(), !f.IsDir() && !f.Mode().IsRegular(), f.Size(), f.ModTime().UnixMilli(), mode})
		}
		if op == "browse" {
			return emit(struct {
				Path    string
				Entries []entry
			}{p, result})
		}
		return emit(result)
	case "metadata":
		modified, e := strconv.ParseInt(paths[1], 10, 64)
		if e != nil {
			return e
		}
		mode, e := strconv.ParseInt(paths[2], 10, 32)
		if e != nil || mode < -1 || mode > 511 {
			return errors.New("invalid metadata mode")
		}
		info, e := c.Lstat(p)
		if e != nil {
			return e
		}
		if (paths[3] == "directory" && !info.IsDir()) || (paths[3] == "file" && !info.Mode().IsRegular()) || (paths[3] != "directory" && paths[3] != "file") {
			return errors.New("metadata target changed type")
		}
		t := time.UnixMilli(modified)
		if e = c.Chtimes(p, info.ModTime(), t); e != nil {
			return e
		}
		if mode >= 0 && (info.Mode().IsRegular() || info.IsDir()) {
			if e = c.Chmod(p, os.FileMode(mode)); e != nil {
				return e
			}
		}
	case "mkdir":
		if e := c.Mkdir(p); e != nil {
			return e
		}
	case "rename": // Standard SFTP rename, never POSIX overwrite extension.
		if _, e := c.Lstat(paths[1]); e == nil {
			return errors.New("destination exists")
		} else if !os.IsNotExist(e) {
			return e
		}
		if e := c.Rename(p, paths[1]); e != nil {
			return e
		}
	case "remove":
		if e := c.Remove(p); e != nil {
			return e
		}
	case "rmdir":
		if e := c.RemoveDirectory(p); e != nil {
			return e
		}
	case "preview":
		return servePreview(c, p, out)
	case "stream":
		return serveStream(c, p, out)
	case "read", "read-from":
		offset, e := transferOffset(op, paths)
		if e != nil {
			return e
		}
		info, e := c.Lstat(p)
		if e != nil {
			return e
		}
		if !info.Mode().IsRegular() || offset > info.Size() {
			return errors.New("not a regular file")
		}
		f, e := c.Open(p)
		if e != nil {
			return e
		}
		if _, e = f.Seek(offset, io.SeekStart); e != nil {
			_ = f.Close()
			return e
		}
		n, e := f.WriteTo(out)
		closeErr := f.Close()
		if e != nil || closeErr != nil {
			return errors.Join(e, closeErr)
		}
		if n != info.Size()-offset {
			return errors.New("source size changed during transfer")
		}
		return nil
	case "write", "write-from":
		offset, e := transferOffset(op, paths)
		if e != nil {
			return e
		}
		flags := os.O_WRONLY | os.O_CREATE | os.O_EXCL
		if offset > 0 {
			info, e := c.Lstat(p)
			if e != nil {
				return e
			}
			if !info.Mode().IsRegular() || info.Size() != offset {
				return errors.New("partial file changed before resume")
			}
			flags = os.O_WRONLY
		}
		f, e := c.OpenFile(p, flags)
		if e != nil {
			return e
		}
		if offset > 0 {
			info, e := f.Stat()
			if e != nil {
				_ = f.Close()
				return e
			}
			if !info.Mode().IsRegular() || info.Size() != offset {
				_ = f.Close()
				return errors.New("partial file changed before resume")
			}
			if _, e = f.Seek(offset, io.SeekStart); e != nil {
				_ = f.Close()
				return e
			}
		}
		_, copyErr := f.ReadFromWithConcurrency(in, 64)
		closeErr := f.Close()
		// The desktop coordinator owns the unique partial file and cleans it or resumes it.
		return errors.Join(copyErr, closeErr)
	default:
		return fmt.Errorf("unsupported operation %q", op)
	}
	return emit(true)
}

func transferOffset(op string, paths []string) (int64, error) {
	if op == "read" || op == "write" {
		return 0, nil
	}
	if len(paths) != 2 {
		return 0, errors.New("missing transfer offset")
	}
	n, e := strconv.ParseInt(paths[1], 10, 64)
	if e != nil || n < 0 {
		return 0, errors.New("invalid transfer offset")
	}
	return n, nil
}

package views

import (
	"crypto/sha256"
	"encoding/hex"
	"io/fs"
)

var assetVersions = map[string]string{}

// SetAssetVersions hashes the given files so Asset can append a content
// version to their URLs. Call it once at startup, before serving requests.
func SetAssetVersions(fsys fs.FS, paths ...string) error {
	for _, p := range paths {
		b, err := fs.ReadFile(fsys, p)
		if err != nil {
			return err
		}
		sum := sha256.Sum256(b)
		assetVersions[p] = hex.EncodeToString(sum[:4])
	}
	return nil
}

// Asset returns the URL for a file under static/, with ?v=<hash> when a
// version is known. A changed file gets a new URL, so CDN and browser caches
// never serve a stale copy.
func Asset(path string) string {
	if v, ok := assetVersions[path]; ok {
		return "/" + path + "?v=" + v
	}
	return "/" + path
}

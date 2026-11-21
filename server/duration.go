package main

import (
	"bytes"
	"encoding/binary"
)

// Read timing from the submitted media itself. This also lets a host with no
// playback device upload a track and keeps all clients on the same clock.
func durationOf(ext string, b []byte) int64 {
	switch ext {
	case ".wav":
		if len(b) < 12 || string(b[:4]) != "RIFF" || string(b[8:12]) != "WAVE" {
			return 0
		}
		var rate, size uint32
		for i := 12; i+8 <= len(b); {
			n := int(binary.LittleEndian.Uint32(b[i+4:]))
			start := i + 8
			if n > len(b)-start {
				return 0
			}
			switch string(b[i : i+4]) {
			case "fmt ":
				if n >= 16 {
					rate = binary.LittleEndian.Uint32(b[start+8:])
				}
			case "data":
				size = uint32(n)
			}
			i = start + n + (n & 1)
		}
		if rate != 0 {
			return int64(size) * 1000 / int64(rate)
		}
	case ".ogg":
		var rate uint32
		var samples int64
		for i := 0; i+27 <= len(b); {
			if string(b[i:i+4]) != "OggS" {
				return 0
			}
			segments := int(b[i+26])
			start := i + 27 + segments
			if start > len(b) {
				return 0
			}
			n := 0
			for _, l := range b[i+27 : start] {
				n += int(l)
			}
			if n > len(b)-start {
				return 0
			}
			if i == 0 {
				if n < 16 || !bytes.Equal(b[start:start+7], []byte("\x01vorbis")) {
					return 0
				}
				rate = binary.LittleEndian.Uint32(b[start+12:])
			}
			if g := int64(binary.LittleEndian.Uint64(b[i+6:])); g >= 0 {
				samples = g
			}
			i = start + n
		}
		if rate > 0 && samples > 0 && samples < 1<<40 {
			return samples * 1000 / int64(rate)
		}
	case ".mp3":
		i := 0
		if len(b) >= 10 && string(b[:3]) == "ID3" {
			i = 10 + (int(b[6]&127) << 21) + (int(b[7]&127) << 14) + (int(b[8]&127) << 7) + int(b[9]&127)
		}
		v1 := []int{0, 32, 40, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320, 0}
		v2 := []int{0, 8, 16, 24, 32, 40, 48, 56, 64, 80, 96, 112, 128, 144, 160, 0}
		var samples int64
		rate := 0
		frames := 0
		for i+4 <= len(b) {
			h := binary.BigEndian.Uint32(b[i:])
			ver := (h >> 19) & 3
			sr := (h >> 10) & 3
			bit := (h >> 12) & 15
			if h>>21 != 0x7ff || ((h>>17)&3) != 1 || ver == 1 || sr == 3 || bit == 0 || bit == 15 {
				if frames > 0 {
					break
				}
				i++
				continue
			}
			hz := [3]int{44100, 48000, 32000}[sr]
			kb := v1[bit]
			count := 1152
			if ver != 3 {
				hz /= 2
				kb = v2[bit]
				count = 576
			}
			if ver == 0 {
				hz /= 2
			}
			length := count*125*kb/hz + int((h>>9)&1)
			if i+length > len(b) || (rate != 0 && rate != hz) {
				break
			}
			frames++
			rate = hz
			samples += int64(count)
			i += length
		}
		if frames >= 2 && rate > 0 {
			return samples * 1000 / int64(rate)
		}
	}
	return 0
}

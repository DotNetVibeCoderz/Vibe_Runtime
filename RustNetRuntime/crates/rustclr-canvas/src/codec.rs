//! Image codecs: BMP, PNG (`zune-png`), JPEG (`zune-jpeg`, baseline and
//! progressive) and GIF (every frame) in; PNG, BMP and JPEG out.
//!
//! Decoded pixels are unpremultiplied 0xAARRGGBB words; the engine converts
//! them to its premultiplied RGBA layout. The decoders started life in
//! Buitenzorg OS's clrhost (`imgdecode.rs`).

use alloc::vec::Vec;

pub struct Picture {
    pub width: usize,
    pub height: usize,
    /// One ARGB buffer per frame, with each frame's delay in milliseconds.
    pub frames: Vec<(Vec<u32>, u32)>,
}

/// The image format a byte stream starts with: 1 BMP, 2 PNG, 3 JPEG, 4 GIF.
pub fn sniff(d: &[u8]) -> i32 {
    if d.len() >= 2 && &d[..2] == b"BM" {
        1
    } else if d.len() >= 8 && &d[..8] == b"\x89PNG\r\n\x1a\n" {
        2
    } else if d.len() >= 3 && d[0] == 0xFF && d[1] == 0xD8 {
        3
    } else if d.len() >= 6 && (&d[..6] == b"GIF87a" || &d[..6] == b"GIF89a") {
        4
    } else {
        0
    }
}

pub fn decode(d: &[u8]) -> Option<Picture> {
    if d.len() >= 2 && &d[..2] == b"BM" {
        return bmp(d);
    }
    if d.len() >= 8 && &d[..8] == b"\x89PNG\r\n\x1a\n" {
        return png(d);
    }
    if d.len() >= 3 && d[0] == 0xFF && d[1] == 0xD8 {
        return jpeg(d);
    }
    if d.len() >= 6 && (&d[..6] == b"GIF87a" || &d[..6] == b"GIF89a") {
        return gif(d);
    }
    None
}

fn one(width: usize, height: usize, px: Vec<u32>) -> Option<Picture> {
    (width > 0 && height > 0 && px.len() == width * height).then(|| Picture { width, height, frames: alloc::vec![(px, 0)] })
}

fn bmp(d: &[u8]) -> Option<Picture> {
    let u32_at = |i: usize| Some(u32::from_le_bytes(d.get(i..i + 4)?.try_into().ok()?));
    let off = u32_at(10)? as usize;
    let w = u32_at(18)? as i32;
    let h = u32_at(22)? as i32;
    let bpp = u16::from_le_bytes(d.get(28..30)?.try_into().ok()?) as usize;
    if w <= 0 || h == 0 || !matches!(bpp, 8 | 24 | 32) || w > 8192 || h.abs() > 8192 {
        return None;
    }
    let header = u32_at(14)? as usize;
    let compression = u32_at(30)?;
    // 32 bpp keeps its alpha when a V3+ header (56 bytes or more) declares an
    // alpha mask; a plain BI_RGB 32-bit file has none.
    let has_alpha = bpp == 32 && header >= 56 && matches!(compression, 0 | 3) && u32_at(14 + 52).unwrap_or(0) != 0;
    let pal: Vec<u32> = if bpp == 8 {
        let n = match u32_at(46)? { 0 => 256, n => (n as usize).min(256) };
        (0..n).map(|k| d.get(14 + header + k * 4..14 + header + k * 4 + 3).map(|c| 0xFF00_0000 | (c[2] as u32) << 16 | (c[1] as u32) << 8 | c[0] as u32).unwrap_or(0xFF00_0000)).collect()
    } else {
        Vec::new()
    };
    let (w, top_down, ah) = (w as usize, h < 0, h.unsigned_abs() as usize);
    let row = (w * bpp / 8 + 3) & !3;
    let mut px = alloc::vec![0u32; w * ah];
    for y in 0..ah {
        let src = off + (if top_down { y } else { ah - 1 - y }) * row;
        for x in 0..w {
            let p = src + x * bpp / 8;
            if bpp == 8 {
                px[y * w + x] = pal.get(*d.get(p)? as usize).copied().unwrap_or(0xFF00_0000);
                continue;
            }
            let (b, g, r) = (*d.get(p)? as u32, *d.get(p + 1)? as u32, *d.get(p + 2)? as u32);
            let a = if has_alpha { *d.get(p + 3)? as u32 } else { 255 };
            px[y * w + x] = a << 24 | r << 16 | g << 8 | b;
        }
    }
    one(w, ah, px)
}

/// 8-bit samples of `channels` (1 gray, 2 gray+alpha, 3 RGB, 4 RGBA) to ARGB.
fn to_argb(raw: &[u8], channels: usize, w: usize, h: usize) -> Option<Vec<u32>> {
    if channels == 0 || raw.len() < w * h * channels {
        return None;
    }
    Some(
        raw.chunks_exact(channels)
            .take(w * h)
            .map(|c| {
                let (r, g, b, a) = match channels {
                    1 => (c[0], c[0], c[0], 255),
                    2 => (c[0], c[0], c[0], c[1]),
                    3 => (c[0], c[1], c[2], 255),
                    _ => (c[0], c[1], c[2], c[3]),
                };
                (a as u32) << 24 | (r as u32) << 16 | (g as u32) << 8 | b as u32
            })
            .collect(),
    )
}

fn png(d: &[u8]) -> Option<Picture> {
    let opts = zune_core::options::DecoderOptions::default().png_set_strip_to_8bit(true).set_max_width(8192).set_max_height(8192);
    let mut dec = zune_png::PngDecoder::new_with_options(d, opts);
    let raw = dec.decode_raw().ok()?;
    let (w, h) = dec.get_dimensions()?;
    let channels = dec.get_colorspace()?.num_components();
    one(w, h, to_argb(&raw, channels, w, h)?)
}

fn jpeg(d: &[u8]) -> Option<Picture> {
    let opts = zune_core::options::DecoderOptions::default()
        .jpeg_set_out_colorspace(zune_core::colorspace::ColorSpace::RGB)
        .set_max_width(8192)
        .set_max_height(8192);
    let mut dec = zune_jpeg::JpegDecoder::new_with_options(d, opts);
    let raw = dec.decode().ok()?;
    let (w, h) = dec.dimensions()?;
    one(w, h, to_argb(&raw, 3, w, h)?)
}

// ---- GIF ------------------------------------------------------------------------

fn gif(d: &[u8]) -> Option<Picture> {
    let w = u16::from_le_bytes([*d.get(6)?, *d.get(7)?]) as usize;
    let h = u16::from_le_bytes([*d.get(8)?, *d.get(9)?]) as usize;
    if w == 0 || h == 0 || w > 4096 || h > 4096 {
        return None;
    }
    let flags = d[10];
    let bg_index = d[11] as usize;
    let mut p = 13;
    let mut global: Vec<u32> = Vec::new();
    if flags & 0x80 != 0 {
        let n = 2usize << (flags & 7);
        global = palette(d.get(p..p + n * 3)?);
        p += n * 3;
    }
    let mut canvas = alloc::vec![0u32; w * h];
    let mut frames: Vec<(Vec<u32>, u32)> = Vec::new();
    let (mut delay, mut transparent, mut disposal): (u32, Option<usize>, u8) = (0, None, 0);
    while p < d.len() && frames.len() < 256 {
        match d[p] {
            0x21 => {
                // extension: graphic control (delay, transparency, disposal), others skipped
                let label = *d.get(p + 1)?;
                p += 2;
                if label == 0xF9 && *d.get(p)? >= 4 {
                    let pf = d[p + 1];
                    delay = u16::from_le_bytes([d[p + 2], d[p + 3]]) as u32 * 10;
                    transparent = (pf & 1 != 0).then_some(d[p + 4] as usize);
                    disposal = (pf >> 2) & 7;
                }
                p = skip_blocks(d, p)?;
            }
            0x2C => {
                let fx = u16::from_le_bytes([*d.get(p + 1)?, *d.get(p + 2)?]) as usize;
                let fy = u16::from_le_bytes([*d.get(p + 3)?, *d.get(p + 4)?]) as usize;
                let fw = u16::from_le_bytes([*d.get(p + 5)?, *d.get(p + 6)?]) as usize;
                let fh = u16::from_le_bytes([*d.get(p + 7)?, *d.get(p + 8)?]) as usize;
                let lf = *d.get(p + 9)?;
                p += 10;
                let local;
                let pal: &[u32] = if lf & 0x80 != 0 {
                    let n = 2usize << (lf & 7);
                    local = palette(d.get(p..p + n * 3)?);
                    p += n * 3;
                    &local
                } else {
                    &global
                };
                let min_code = *d.get(p)? as u32;
                p += 1;
                let mut data = Vec::new();
                loop {
                    let n = *d.get(p)? as usize;
                    p += 1;
                    if n == 0 {
                        break;
                    }
                    data.extend_from_slice(d.get(p..p + n)?);
                    p += n;
                }
                let indices = lzw(&data, min_code, fw * fh)?;
                let before = if disposal == 3 { Some(canvas.clone()) } else { None };
                let interlaced = lf & 0x40 != 0;
                for (k, &ix) in indices.iter().enumerate().take(fw * fh) {
                    let row = if interlaced { interlace_row(k / fw, fh) } else { k / fw };
                    let (x, y) = (fx + k % fw, fy + row);
                    if x >= w || y >= h || Some(ix as usize) == transparent {
                        continue;
                    }
                    if let Some(c) = pal.get(ix as usize) {
                        canvas[y * w + x] = *c;
                    }
                }
                frames.push((canvas.clone(), delay.max(20)));
                // disposal for the next frame: 2 = clear the area, 3 = restore
                match disposal {
                    2 => {
                        let bg = if transparent.is_some() { 0 } else { global.get(bg_index).copied().unwrap_or(0) };
                        for y in fy..(fy + fh).min(h) {
                            for x in fx..(fx + fw).min(w) {
                                canvas[y * w + x] = bg;
                            }
                        }
                    }
                    3 => {
                        if let Some(b) = before {
                            canvas = b;
                        }
                    }
                    _ => {}
                }
                transparent = None;
                disposal = 0;
                delay = 0;
            }
            0x3B => break,
            _ => return None,
        }
    }
    if frames.is_empty() {
        return None;
    }
    if frames.len() == 1 {
        frames[0].1 = 0;
    }
    Some(Picture { width: w, height: h, frames })
}

fn palette(b: &[u8]) -> Vec<u32> {
    b.chunks_exact(3).map(|c| 0xFF00_0000 | (c[0] as u32) << 16 | (c[1] as u32) << 8 | c[2] as u32).collect()
}

fn skip_blocks(d: &[u8], mut p: usize) -> Option<usize> {
    loop {
        let n = *d.get(p)? as usize;
        p += 1 + n;
        if n == 0 {
            return Some(p);
        }
    }
}

/// The row an interlaced GIF's `k`-th stored row lands on (passes 8/8/4/2).
fn interlace_row(k: usize, h: usize) -> usize {
    let passes = [(0usize, 8usize), (4, 8), (2, 4), (1, 2)];
    let mut k = k;
    for (start, step) in passes {
        let n = if h > start { (h - start).div_ceil(step) } else { 0 };
        if k < n {
            return start + k * step;
        }
        k -= n;
    }
    0
}

/// Write the string of dictionary entry `c` (walking the prefixes back).
fn emit(prefix: &[u16], suffix: &[u8], c: u32, stack: &mut Vec<u8>, out: &mut Vec<u8>) {
    stack.clear();
    let mut c = c as usize;
    while c != u16::MAX as usize && c < prefix.len() && stack.len() < 4096 {
        stack.push(suffix[c]);
        c = prefix[c] as usize;
    }
    out.extend(stack.iter().rev());
}

/// GIF's variable-width LZW: `min` = the minimum code size.
fn lzw(data: &[u8], min: u32, max_out: usize) -> Option<Vec<u8>> {
    if !(2..=11).contains(&min) {
        return None;
    }
    let clear = 1u32 << min;
    let end = clear + 1;
    let mut size = min + 1;
    // the dictionary as (prefix, last byte, first byte, length)
    let mut prefix: Vec<u16> = Vec::with_capacity(4096);
    let mut suffix: Vec<u8> = Vec::with_capacity(4096);
    let mut first: Vec<u8> = Vec::with_capacity(4096);
    let reset = |prefix: &mut Vec<u16>, suffix: &mut Vec<u8>, first: &mut Vec<u8>| {
        prefix.clear();
        suffix.clear();
        first.clear();
        for i in 0..clear as usize {
            prefix.push(u16::MAX);
            suffix.push(i as u8);
            first.push(i as u8);
        }
        prefix.push(u16::MAX);
        suffix.push(0);
        first.push(0); // clear
        prefix.push(u16::MAX);
        suffix.push(0);
        first.push(0); // end
    };
    reset(&mut prefix, &mut suffix, &mut first);
    let mut out = Vec::with_capacity(max_out);
    let (mut bits, mut nbits, mut pos) = (0u32, 0u32, 0usize);
    let mut prev: Option<u32> = None;
    let mut stack = Vec::with_capacity(4096);
    loop {
        while nbits < size {
            if pos >= data.len() {
                return Some(out);
            }
            bits |= (data[pos] as u32) << nbits;
            nbits += 8;
            pos += 1;
        }
        let code = bits & ((1 << size) - 1);
        bits >>= size;
        nbits -= size;
        if code == clear {
            reset(&mut prefix, &mut suffix, &mut first);
            size = min + 1;
            prev = None;
            continue;
        }
        if code == end {
            return Some(out);
        }
        let n = prefix.len() as u32;
        match prev {
            None => {
                if code >= n {
                    return None;
                }
                emit(&prefix, &suffix, code, &mut stack, &mut out);
            }
            Some(pc) => {
                let fb = if code < n { first[code as usize] } else if code == n { first[pc as usize] } else { return None };
                if n < 4096 {
                    prefix.push(pc as u16);
                    suffix.push(fb);
                    first.push(first[pc as usize]);
                }
                emit(&prefix, &suffix, code, &mut stack, &mut out);
                if prefix.len() as u32 == (1 << size) && size < 12 {
                    size += 1;
                }
            }
        }
        prev = Some(code);
        if out.len() >= max_out {
            return Some(out);
        }
    }
}


// ---- encoders ----------------------------------------------------------------

fn crc32(data: &[u8]) -> u32 {
    let mut c = 0xFFFF_FFFFu32;
    for &b in data {
        c ^= b as u32;
        for _ in 0..8 {
            c = if c & 1 != 0 { 0xEDB8_8320 ^ (c >> 1) } else { c >> 1 };
        }
    }
    !c
}

fn chunk(out: &mut Vec<u8>, kind: &[u8; 4], data: &[u8]) {
    out.extend_from_slice(&(data.len() as u32).to_be_bytes());
    let start = out.len();
    out.extend_from_slice(kind);
    out.extend_from_slice(data);
    let crc = crc32(&out[start..]);
    out.extend_from_slice(&crc.to_be_bytes());
}

/// PNG, 8-bit RGBA (or RGB when every pixel is opaque), from ARGB words.
pub fn encode_png(w: usize, h: usize, argb: &[u32]) -> Vec<u8> {
    let opaque = argb.iter().all(|p| p >> 24 == 0xFF);
    let ch = if opaque { 3 } else { 4 };
    let mut raw = Vec::with_capacity(h * (w * ch + 1));
    for y in 0..h {
        raw.push(0); // filter: none
        for &p in &argb[y * w..y * w + w] {
            raw.extend_from_slice(&[(p >> 16) as u8, (p >> 8) as u8, p as u8]);
            if !opaque {
                raw.push((p >> 24) as u8);
            }
        }
    }
    let mut out = Vec::new();
    out.extend_from_slice(b"\x89PNG\r\n\x1a\n");
    let mut ihdr = Vec::new();
    ihdr.extend_from_slice(&(w as u32).to_be_bytes());
    ihdr.extend_from_slice(&(h as u32).to_be_bytes());
    ihdr.extend_from_slice(&[8, if opaque { 2 } else { 6 }, 0, 0, 0]);
    chunk(&mut out, b"IHDR", &ihdr);
    chunk(&mut out, b"IDAT", &miniz_oxide::deflate::compress_to_vec_zlib(&raw, 6));
    chunk(&mut out, b"IEND", &[]);
    out
}

/// 32-bit BMP (BITFIELDS with an alpha mask, top-down rows stored bottom-up).
pub fn encode_bmp(w: usize, h: usize, argb: &[u32]) -> Vec<u8> {
    let header = 14 + 108;
    let size = header + w * h * 4;
    let mut out = Vec::with_capacity(size);
    out.extend_from_slice(b"BM");
    out.extend_from_slice(&(size as u32).to_le_bytes());
    out.extend_from_slice(&[0, 0, 0, 0]);
    out.extend_from_slice(&(header as u32).to_le_bytes());
    out.extend_from_slice(&108u32.to_le_bytes()); // BITMAPV4HEADER
    out.extend_from_slice(&(w as i32).to_le_bytes());
    out.extend_from_slice(&(h as i32).to_le_bytes());
    out.extend_from_slice(&1u16.to_le_bytes());
    out.extend_from_slice(&32u16.to_le_bytes());
    out.extend_from_slice(&3u32.to_le_bytes()); // BI_BITFIELDS
    out.extend_from_slice(&((w * h * 4) as u32).to_le_bytes());
    out.extend_from_slice(&3780i32.to_le_bytes()); // 96 dpi
    out.extend_from_slice(&3780i32.to_le_bytes());
    out.extend_from_slice(&[0; 8]);
    for m in [0x00FF_0000u32, 0x0000_FF00, 0x0000_00FF, 0xFF00_0000] {
        out.extend_from_slice(&m.to_le_bytes());
    }
    out.extend_from_slice(b"BGRs"); // LCS_WINDOWS_COLOR_SPACE
    out.extend_from_slice(&[0; 48]);
    for y in (0..h).rev() {
        for &p in &argb[y * w..y * w + w] {
            out.extend_from_slice(&p.to_le_bytes());
        }
    }
    out
}

/// Baseline JPEG at `quality` (1..=100); alpha is dropped.
pub fn encode_jpeg(w: usize, h: usize, argb: &[u32], quality: u8) -> Vec<u8> {
    let mut rgb = Vec::with_capacity(w * h * 3);
    for &p in argb {
        rgb.extend_from_slice(&[(p >> 16) as u8, (p >> 8) as u8, p as u8]);
    }
    let mut out = Vec::new();
    let enc = jpeg_encoder::Encoder::new(&mut out, quality.clamp(1, 100));
    if enc.encode(&rgb, w.min(65535) as u16, h.min(65535) as u16, jpeg_encoder::ColorType::Rgb).is_err() {
        return Vec::new();
    }
    out
}

/// A zlib stream of `data` (deflate level 6).
pub fn zlib_compress(data: &[u8]) -> Vec<u8> {
    miniz_oxide::deflate::compress_to_vec_zlib(data, 6)
}

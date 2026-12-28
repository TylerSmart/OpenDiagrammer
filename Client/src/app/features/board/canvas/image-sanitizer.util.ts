const DANGEROUS_SVG_TAGS = new Set([
  'script',
  'foreignobject',
  'iframe',
  'object',
  'embed',
  'link',
  'meta',
  'base',
  'audio',
  'video',
  'form',
  'input',
  'textarea',
  'button',
]);

const MAX_IMAGE_FILE_BYTES = 5 * 1024 * 1024;
const MAX_RASTER_DIM_PX = 1200;
const INITIAL_FIT_MAX_W = 480;
const INITIAL_FIT_MAX_H = 360;

/**
 * Parses and strips dangerous elements/attributes from SVG markup so pasted or dropped
 * vector graphics cannot execute scripts inside <img> or data:image/svg+xml exports.
 */
export function sanitizeSvgMarkup(rawSvg: string): string | null {
  if (!rawSvg || !/<svg[\s>]/i.test(rawSvg)) {
    return null;
  }

  if (typeof DOMParser !== 'undefined' && typeof XMLSerializer !== 'undefined') {
    const parser = new DOMParser();
    const doc = parser.parseFromString(rawSvg.trim(), 'image/svg+xml');
    if (doc.querySelector('parsererror')) {
      return null;
    }
    const root = doc.documentElement;
    if (!root || root.tagName.toLowerCase() !== 'svg') {
      return null;
    }

    const cleanNode = (node: Element): void => {
      for (const child of Array.from(node.children)) {
        const tagLower = child.tagName.toLowerCase();
        if (DANGEROUS_SVG_TAGS.has(tagLower)) {
          child.remove();
          continue;
        }
        cleanNode(child);
      }

      for (const attr of Array.from(node.attributes)) {
        const nameLower = attr.name.toLowerCase();
        const val = attr.value.trim();

        if (nameLower.startsWith('on')) {
          node.removeAttribute(attr.name);
          continue;
        }

        if (nameLower === 'href' || nameLower === 'xlink:href' || nameLower === 'src') {
          if (!val.startsWith('#')) {
            node.removeAttribute(attr.name);
          }
          continue;
        }

        if (
          nameLower === 'style' &&
          (/javascript\s*:/i.test(val) ||
            /expression\s*\(/i.test(val) ||
            /url\(\s*['"]?\s*(?!#)/i.test(val))
        ) {
          node.removeAttribute(attr.name);
        }
      }
    };

    cleanNode(root);
    if (!root.getAttribute('xmlns')) {
      root.setAttribute('xmlns', 'http://www.w3.org/2000/svg');
    }
    return new XMLSerializer().serializeToString(root);
  }

  return rawSvg
    .replace(
      /<(script|foreignObject|iframe|object|embed|link|meta|base|audio|video|form|input|textarea|button)\b[^>]*>[\s\S]*?<\/\1>/gi,
      '',
    )
    .replace(/<(script|foreignObject|iframe|object|embed|link|meta|base|input)\b[^>]*\/?>/gi, '')
    .replace(/\s+on[a-z]+\s*=\s*(?:"[^"]*"|'[^']*'|[^\s>]+)/gi, '');
}

function extractSvgDimensions(svgText: string): { width: number; height: number } {
  const vbMatch = /viewBox\s*=\s*["']\s*[-0-9.]+\s+[-0-9.]+\s+([0-9.]+)\s+([0-9.]+)/i.exec(svgText);
  const wMatch = /\bwidth\s*=\s*["']([0-9.]+)(?:px)?["']/i.exec(svgText);
  const hMatch = /\bheight\s*=\s*["']([0-9.]+)(?:px)?["']/i.exec(svgText);

  let width = wMatch ? parseFloat(wMatch[1]) : NaN;
  let height = hMatch ? parseFloat(hMatch[1]) : NaN;
  if ((!Number.isFinite(width) || !Number.isFinite(height)) && vbMatch) {
    width = Number.isFinite(width) ? width : parseFloat(vbMatch[1]);
    height = Number.isFinite(height) ? height : parseFloat(vbMatch[2]);
  }

  const rawW = Number.isFinite(width) && width > 0 ? width : 240;
  const rawH = Number.isFinite(height) && height > 0 ? height : 160;
  return fitDimensionsWithinBox(rawW, rawH, INITIAL_FIT_MAX_W, INITIAL_FIT_MAX_H);
}

export function fitDimensionsWithinBox(
  naturalWidth: number,
  naturalHeight: number,
  maxWidth = INITIAL_FIT_MAX_W,
  maxHeight = INITIAL_FIT_MAX_H,
): { width: number; height: number } {
  const w = Math.max(40, naturalWidth);
  const h = Math.max(30, naturalHeight);
  const scale = Math.min(1, maxWidth / w, maxHeight / h);
  return {
    width: Math.max(40, Math.round(w * scale)),
    height: Math.max(30, Math.round(h * scale)),
  };
}

function utf8ToBase64(text: string): string {
  const bytes = new TextEncoder().encode(text);
  let binary = '';
  for (const byte of bytes) {
    binary += String.fromCharCode(byte);
  }
  return btoa(binary);
}

export function svgToSafeDataUrl(
  rawSvg: string,
): { dataUrl: string; width: number; height: number } | null {
  const sanitized = sanitizeSvgMarkup(rawSvg);
  if (!sanitized) {
    return null;
  }
  const dims = extractSvgDimensions(sanitized);
  const dataUrl = `data:image/svg+xml;base64,${utf8ToBase64(sanitized)}`;
  if (!validateSafeImageDataUrl(dataUrl)) {
    return null;
  }
  return { dataUrl, ...dims };
}

export function validateSafeImageDataUrl(url: string | undefined | null): boolean {
  if (!url || typeof url !== 'string') {
    return false;
  }
  const trimmed = url.trim();
  if (trimmed.length > 2_500_000) {
    return false;
  }
  return /^data:image\/(?:png|jpeg|jpg|webp|gif|svg\+xml);base64,[A-Za-z0-9+/=]+$/i.test(trimmed);
}

export async function processImageFileForCanvas(
  file: File,
): Promise<{ dataUrl: string; width: number; height: number } | null> {
  if (!file || file.size > MAX_IMAGE_FILE_BYTES) {
    return null;
  }

  const mime = (file.type || '').toLowerCase();
  const isSvg = mime === 'image/svg+xml' || file.name.toLowerCase().endsWith('.svg');
  if (isSvg) {
    const rawSvg = await file.text();
    return svgToSafeDataUrl(rawSvg);
  }

  if (!['image/png', 'image/jpeg', 'image/jpg', 'image/webp', 'image/gif'].includes(mime)) {
    return null;
  }

  const rawDataUrl = await new Promise<string | null>((resolve) => {
    const reader = new FileReader();
    reader.onload = () => resolve(typeof reader.result === 'string' ? reader.result : null);
    reader.onerror = () => resolve(null);
    reader.readAsDataURL(file);
  });

  if (!rawDataUrl || !validateSafeImageDataUrl(rawDataUrl)) {
    return null;
  }

  if (typeof Image === 'undefined' || typeof document === 'undefined') {
    return { dataUrl: rawDataUrl, width: 240, height: 160 };
  }

  return await new Promise<{ dataUrl: string; width: number; height: number } | null>((resolve) => {
    const img = new Image();
    img.onload = () => {
      const natW = img.naturalWidth || 240;
      const natH = img.naturalHeight || 160;
      const displayDims = fitDimensionsWithinBox(natW, natH, INITIAL_FIT_MAX_W, INITIAL_FIT_MAX_H);

      if (mime === 'image/gif' || (natW <= MAX_RASTER_DIM_PX && natH <= MAX_RASTER_DIM_PX)) {
        resolve({ dataUrl: rawDataUrl, ...displayDims });
        return;
      }

      const scale = Math.min(1, MAX_RASTER_DIM_PX / natW, MAX_RASTER_DIM_PX / natH);
      const targetW = Math.max(1, Math.round(natW * scale));
      const targetH = Math.max(1, Math.round(natH * scale));
      const canvas = document.createElement('canvas');
      canvas.width = targetW;
      canvas.height = targetH;
      const ctx = canvas.getContext('2d');
      if (!ctx) {
        resolve({ dataUrl: rawDataUrl, ...displayDims });
        return;
      }
      ctx.drawImage(img, 0, 0, targetW, targetH);
      const outMime = mime === 'image/jpeg' || mime === 'image/jpg' ? 'image/jpeg' : 'image/png';
      const downscaled = canvas.toDataURL(outMime, 0.9);
      resolve({
        dataUrl: validateSafeImageDataUrl(downscaled) ? downscaled : rawDataUrl,
        ...displayDims,
      });
    };
    img.onerror = () => resolve(null);
    img.src = rawDataUrl;
  });
}

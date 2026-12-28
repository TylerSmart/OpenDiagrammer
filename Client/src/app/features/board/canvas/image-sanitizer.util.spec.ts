import { describe, expect, it } from 'vitest';
import {
  sanitizeSvgMarkup,
  svgToSafeDataUrl,
  validateSafeImageDataUrl,
} from './image-sanitizer.util';

describe('image-sanitizer.util', () => {
  it('strips script tags, foreignObject, unsafe hrefs, and inline event handlers from SVG markup', () => {
    const dirtySvg =
      '<svg width="200" height="120" onload="alert(1)"><script>window.pwn=1</script><foreignObject><div>bad</div></foreignObject><a href="javascript:alert(1)"><circle cx="50" cy="50" r="30" onclick="steal()" fill="#2563eb"/></a></svg>';

    const cleaned = sanitizeSvgMarkup(dirtySvg);
    expect(cleaned).not.toBeNull();
    expect(cleaned!).not.toContain('<script');
    expect(cleaned!.toLowerCase()).not.toContain('foreignobject');
    expect(cleaned!).not.toContain('onload');
    expect(cleaned!).not.toContain('onclick');
    expect(cleaned!).not.toContain('javascript:');
    expect(cleaned!).toContain('<circle');
    expect(cleaned!).toContain('xmlns="http://www.w3.org/2000/svg"');
  });

  it('converts safe SVG markup to a validated base64 data URL and rejects remote URLs', () => {
    const result = svgToSafeDataUrl(
      '<svg width="160" height="80" xmlns="http://www.w3.org/2000/svg"><rect width="160" height="80" /></svg>',
    );
    expect(result).not.toBeNull();
    expect(result!.width).toBe(160);
    expect(result!.height).toBe(80);
    expect(result!.dataUrl.startsWith('data:image/svg+xml;base64,')).toBe(true);
    expect(validateSafeImageDataUrl(result!.dataUrl)).toBe(true);

    expect(validateSafeImageDataUrl('https://evil.example/img.png')).toBe(false);
    expect(validateSafeImageDataUrl('javascript:alert(1)')).toBe(false);
    expect(validateSafeImageDataUrl('data:text/html;base64,PHNjcmlwdD4=')).toBe(false);
  });
});

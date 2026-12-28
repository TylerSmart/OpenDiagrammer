const MERMAID_HEADER_REGEX =
  /^(?:(?:flowchart|graph)\s+(?:TD|TB|LR|RL|BT)\b|classDiagram\b|erDiagram\b)/i;

const MERMAID_CONNECTOR_REGEX = /(?:-->|---|-\.->|==>|<\|--|--\|>|\|\|--|\}o--|o\{)/;

const CODE_FENCE_REGEX = /^```(?:mermaid)?\s*\n([\s\S]*?)\n?```$/i;

export function looksLikeMermaidCode(rawText: string | null | undefined): boolean {
  if (!rawText) {
    return false;
  }

  let normalized = rawText.replace(/\r\n/g, '\n').trim();
  if (!normalized) {
    return false;
  }

  const fenceMatch = CODE_FENCE_REGEX.exec(normalized);
  if (fenceMatch) {
    normalized = fenceMatch[1].trim();
  }

  const lines = normalized
    .split('\n')
    .map((line) => line.trim())
    .filter((line) => line.length > 0 && !line.startsWith('%%'));

  if (lines.length === 0) {
    return false;
  }

  if (!MERMAID_HEADER_REGEX.test(lines[0])) {
    return false;
  }

  return lines.length >= 2 || MERMAID_CONNECTOR_REGEX.test(normalized);
}

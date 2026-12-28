import { looksLikeMermaidCode } from './mermaid-detect.util';

describe('looksLikeMermaidCode', () => {
  it('detects flowchart, graph, classDiagram, and erDiagram snippets', () => {
    expect(looksLikeMermaidCode('flowchart LR\n  a[API] --> b[(DB)]')).toBe(true);
    expect(looksLikeMermaidCode('```mermaid\nflowchart TD\n  A --> B\n```')).toBe(true);
    expect(looksLikeMermaidCode('%% comment\ngraph TD\n  A --> B')).toBe(true);
    expect(looksLikeMermaidCode('classDiagram\n  A <|-- B')).toBe(true);
    expect(looksLikeMermaidCode('erDiagram\n  USER ||--o{ ORDER : places')).toBe(true);
  });

  it('rejects plain text, single-word headers, and non-mermaid code', () => {
    expect(looksLikeMermaidCode('')).toBe(false);
    expect(looksLikeMermaidCode('hello world')).toBe(false);
    expect(looksLikeMermaidCode('flowchart LR')).toBe(false);
    expect(looksLikeMermaidCode('sequenceDiagram\n  A->>B: Hi')).toBe(false);
    expect(looksLikeMermaidCode('SELECT * FROM users;')).toBe(false);
  });
});

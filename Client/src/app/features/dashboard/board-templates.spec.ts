import { BOARD_TEMPLATES, NON_BLANK_BOARD_TEMPLATES } from './board-templates';

describe('board-templates', () => {
  it('defines blank template first and 5 starter templates', () => {
    expect(BOARD_TEMPLATES.length).toBe(6);
    expect(BOARD_TEMPLATES[0].id).toBe('blank');
    expect(BOARD_TEMPLATES[0].buildCanvasData()).toBeNull();
    expect(NON_BLANK_BOARD_TEMPLATES.length).toBe(5);
  });

  it('produces valid shapes and connections referencing existing shape IDs for every non-blank template', () => {
    for (const tpl of NON_BLANK_BOARD_TEMPLATES) {
      const data = tpl.buildCanvasData();
      expect(data, tpl.id).not.toBeNull();
      expect(data!.shapes.length, `${tpl.id} shapes`).toBeGreaterThan(0);

      const ids = new Set(data!.shapes.map((s) => s.id));
      expect(ids.size, `${tpl.id} unique shape ids`).toBe(data!.shapes.length);

      for (const conn of data!.connections) {
        expect(ids.has(conn.sourceShapeId), `${tpl.id} conn ${conn.id} source`).toBe(true);
        if (conn.targetShapeId) {
          expect(ids.has(conn.targetShapeId), `${tpl.id} conn ${conn.id} target`).toBe(true);
        }
      }
    }
  });
});

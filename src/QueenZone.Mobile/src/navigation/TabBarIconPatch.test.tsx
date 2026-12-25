import { readFileSync } from 'node:fs';
import { join } from 'node:path';

const packageRoot = join(__dirname, '../../node_modules/@react-navigation/bottom-tabs');

describe('TabBarIcon Fabric patch (#2673)', () => {
  it('uses the patched bottom-tabs version', () => {
    const manifest = JSON.parse(readFileSync(join(packageRoot, 'package.json'), 'utf8'));
    expect(manifest.version).toBe('7.22.1');
  });

  it.each(['activeOpacity', 'inactiveOpacity'])(
    'keeps the installed %s layer as a real native view',
    (opacity) => {
      const source = readFileSync(join(packageRoot, 'lib/module/views/TabBarIcon.js'), 'utf8');
      const opacityIndex = source.indexOf(`opacity: ${opacity}`);
      expect(opacityIndex).toBeGreaterThan(-1);

      const viewStart = source.lastIndexOf('_jsx(View, {', opacityIndex);
      expect(viewStart).toBeGreaterThan(-1);
      const layerProps = source.slice(viewStart, opacityIndex);
      expect(layerProps).toMatch(/^_jsx\(View, \{\s*collapsable: false,\s*style:/);
      expect(source.match(/collapsable: false/g)).toHaveLength(2);
    },
  );
});

import { render, screen } from '@testing-library/react-native';
import RenderHTML from '@native-html/render';
import { parse } from 'react-native-svg';
import { inlineStyles } from 'react-native-svg/css';

it('applies SVG selectors to the matching child and preserves inline priority', () => {
  const ast = parse(
    '<svg><style>g > path.mark { fill: red } #other { fill: blue }</style>' +
      '<g><path class="mark" d="M0 0"/><path id="other" style="fill:green" d="M1 1"/></g>' +
      '<path class="mark" d="M2 2"/></svg>',
    inlineStyles,
  );
  expect(ast?.children[1]).toMatchObject({
    props: { children: [
      { props: { style: { fill: 'red' } } },
      { props: { style: { fill: 'green' } } },
    ] },
  });
  expect(ast?.children[2]).not.toMatchObject({ props: { style: { fill: 'red' } } });
});

it('renders an accessible HTML heading with nested text from the native parser', async () => {
  await render(
    <RenderHTML contentWidth={320} source={{ html: '<h2>News <em>&amp; forum</em></h2>' }} />,
  );
  expect(screen.getByRole('header', { name: 'News & forum' })).toBeOnTheScreen();
});

import { defineConfig, globalIgnores } from 'eslint/config';
import nextVitals from 'eslint-config-next/core-web-vitals';
import nextTypescript from 'eslint-config-next/typescript';

export default defineConfig([
  ...nextVitals,
  ...nextTypescript,
  {
    files: ['**/*.{js,jsx,ts,tsx}'],
    rules: {
      'no-restricted-syntax': ['error',
        {
          selector: "JSXOpeningElement[name.name='select']",
          message: 'Use the shared Select component; native select menus are browser-controlled and cannot follow the site design.',
        },
        {
          selector: "JSXOpeningElement[name.name='option']",
          message: 'Use SelectItem from the shared Select component instead of a native option.',
        },
        {
          selector: "JSXOpeningElement[name.name='optgroup']",
          message: 'Use SelectGroup and SelectLabel from the shared Select component instead of a native optgroup.',
        },
      ],
    },
  },
  globalIgnores(['.next/**', 'out/**', 'next-env.d.ts']),
]);

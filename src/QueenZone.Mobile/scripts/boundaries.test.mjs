import assert from 'node:assert/strict';
import { test } from 'node:test';
import { ESLint } from 'eslint';

// no-restricted-imports does not need type information. Disable parserOptions.project
// in this test ESLint instance so lintText probes are not required to exist in the
// TypeScript projects (#2584 type-aware lint). Keep the same screen/UI import policy.
const eslint = new ESLint({
  overrideConfig: [
    {
      files: ['**/*.{ts,tsx}'],
      languageOptions: {
        parserOptions: {
          project: false,
          projectService: false,
        },
      },
      rules: {
        '@typescript-eslint/no-floating-promises': 'off',
        '@typescript-eslint/no-misused-promises': 'off',
        '@typescript-eslint/await-thenable': 'off',
        '@typescript-eslint/only-throw-error': 'off',
        '@typescript-eslint/prefer-promise-reject-errors': 'off',
        '@typescript-eslint/switch-exhaustiveness-check': 'off',
        '@typescript-eslint/consistent-type-imports': 'off',
      },
    },
  ],
});

async function boundaryErrors(code, filePath = 'src/screens/account/BoundaryProbe.tsx') {
  const [result] = await eslint.lintText(code, { filePath });
  assert.equal(result.fatalErrorCount, 0, `${filePath}: ${JSON.stringify(result.messages)}`);
  return result.messages.filter(message => message.ruleId === 'no-restricted-imports');
}

test('screens cannot bypass feature APIs or storage services through aliases or barrels', async () => {
  for (const code of [
    "import { fetchJson as request } from '../../api/client'; void request;",
    "import { sendJson } from '../../api'; void sendJson;",
    "import * as api from '../../api/index'; void api;",
    "import storage from '@react-native-async-storage/async-storage'; void storage;",
    "import * as store from 'expo-secure-store'; void store;",
    "import { NativeModules } from 'react-native'; void NativeModules;",
  ]) assert.ok((await boundaryErrors(code)).length > 0, code);
});

test('typed feature calls, transport types and test doubles remain allowed', async () => {
  for (const code of [
    "import { fetchAccountProfile } from '../../api/account'; void fetchAccountProfile;",
    "import { fetchAlbumDetail } from '../../api'; void fetchAlbumDetail;",
    "import { ApiError, isOfflineFailure } from '../../api/client'; void ApiError; void isOfflineFailure;",
    "import type { FetchJsonOptions } from '../../api/client'; type Options = FetchJsonOptions;",
  ]) assert.deepEqual(await boundaryErrors(code), [], code);
  assert.deepEqual(await boundaryErrors("import { sendJson } from '../../api/client'; void sendJson;", 'src/screens/account/BoundaryProbe.test.tsx'), []);
});

import AsyncStorage from '@react-native-async-storage/async-storage';
import { clearDeletionReceipt, loadDeletionReceipt, saveDeletionReceipt } from './accountDeletionReceipt';

beforeEach(async () => { await AsyncStorage.clear(); });

it('retains a deletion receipt across sign-out and removes it explicitly', async () => {
  const receipt = { token: 'private-receipt', title: 'Requested', message: 'Processing' };
  expect(await loadDeletionReceipt()).toBeNull();
  await saveDeletionReceipt(receipt);
  expect(await loadDeletionReceipt()).toEqual(receipt);
  await clearDeletionReceipt();
  expect(await loadDeletionReceipt()).toBeNull();
});

it.each(['{broken', 'null', '{}', '{"token":7}'])('ignores damaged receipt %s', async stored => {
  await AsyncStorage.setItem('queenzone.accountDeletionReceipt', stored);
  expect(await loadDeletionReceipt()).toBeNull();
});

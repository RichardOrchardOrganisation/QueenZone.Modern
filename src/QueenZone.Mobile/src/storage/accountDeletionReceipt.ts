import AsyncStorage from '@react-native-async-storage/async-storage';

const key = 'queenzone.accountDeletionReceipt';
export type DeletionReceipt = { token: string; title: string; message: string };

export async function loadDeletionReceipt(): Promise<DeletionReceipt | null> {
  const stored = await AsyncStorage.getItem(key);
  if (!stored) return null;
  try {
    const parsed = JSON.parse(stored) as DeletionReceipt;
    return typeof parsed.token === 'string' ? parsed : null;
  } catch {
    // A damaged local receipt does not block account settings.
    return null;
  }
}

export function saveDeletionReceipt(receipt: DeletionReceipt) {
  return AsyncStorage.setItem(key, JSON.stringify(receipt));
}

export function clearDeletionReceipt() {
  return AsyncStorage.removeItem(key);
}

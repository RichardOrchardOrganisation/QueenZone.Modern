import { fetchJson, sendJson } from './client';
import { parseDeletionRequested, parseMemberProfile, type MessagePrivacy, type ThemePreferenceSetting } from './me';

export async function fetchAccountProfile(accessToken: string) {
  return parseMemberProfile(await fetchJson('/me', { accessToken }));
}

export async function updateAccountProfile(accessToken: string, changes: { displayName?: string; messagePrivacy?: MessagePrivacy }) {
  return parseMemberProfile(await sendJson('/me', { method: 'PATCH', accessToken, body: changes }));
}

export async function updateAccountTheme(accessToken: string, themePreference: ThemePreferenceSetting) {
  await sendJson('/me', { method: 'PATCH', accessToken, body: { themePreference } });
}

export async function removeAccountAvatar(accessToken: string) {
  return parseMemberProfile(await sendJson('/me/avatar', { method: 'DELETE', accessToken }));
}

export async function claimLegacyAccount(accessToken: string, legacyUserId: number, adoptDisplayName: boolean) {
  return parseMemberProfile(await sendJson('/me/legacy-link', { accessToken, body: { legacyUserId, adoptDisplayName } }));
}

export async function unlinkLegacyAccount(accessToken: string) {
  return parseMemberProfile(await sendJson('/me/legacy-link', { method: 'DELETE', accessToken }));
}

export async function requestAccountDeletion(accessToken: string, confirmation: string) {
  return parseDeletionRequested(await sendJson('/me/deletion-request', { accessToken, body: { confirmation, immediate: true } }));
}

export async function cancelAccountDeletion(accessToken: string) {
  return parseMemberProfile(await sendJson('/me/deletion-request/cancel', { accessToken }));
}

export async function fetchAccountDeletionStatus(receipt: string): Promise<'complete' | 'processing'> {
  const result = await fetchJson('/account-deletion-status', { query: { receipt } }) as { status?: string };
  return result.status === 'complete' ? 'complete' : 'processing';
}

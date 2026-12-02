import AsyncStorage from '@react-native-async-storage/async-storage';

export const widgetPromptDismissedKey = 'queenzone.mobile.widgetPromptDismissed';

export async function isWidgetPromptDismissed() {
  return await AsyncStorage.getItem(widgetPromptDismissedKey) === 'true';
}

export function dismissWidgetPrompt() {
  return AsyncStorage.setItem(widgetPromptDismissedKey, 'true');
}

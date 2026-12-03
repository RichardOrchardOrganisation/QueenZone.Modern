export const MOBILE_AREAS = ['home', 'news', 'photos', 'archive', 'forum', 'account', 'messages', 'auth'];
export const WEB_AREAS = [...MOBILE_AREAS, 'static', 'admin'];

// Frozen rollout ceiling: each rollout PR lowers it; it must equal-or-exceed the
// pending list length. Never fetch a baseline ref to determine this constant.
export const PENDING_ADMIN_CEILING = 14;
export const CONFIRM_ONLY_ADMIN_PAGES = Object.freeze({
  'Pages/Admin/NewsDiscovery/**': 'AI and editorial side effects',
  'Pages/Admin/Search/Index.cshtml': 'Search index rebuild',
  'Pages/Admin/Photos/Action.cshtml': 'Thumbnail regeneration',
  'Pages/Admin/Crosswords/Index.cshtml': 'Bulk publish',
  'Pages/Admin/Members/Action.cshtml': 'Suspend or bulk hide',
  'Pages/Admin/Members/ForumAuthorAction.cshtml': 'Suspend or bulk hide',
  'Pages/Admin/ReviewerAccounts/**': 'Password changes',
});
export const GET_WRITES_ADMIN_PAGES = Object.freeze([
  'Pages/Admin/ForumReports/Detail.cshtml',
  'Pages/Admin/PrivateMessages/Detail.cshtml',
]);
export const SIGN_IN = new Set(['none', 'member', 'admin']);

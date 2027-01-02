# Feature map

Machine-readable map of every mobile screen and web page (public, member and admin).
Agents and the verify skills read these JSON files; do not hand-edit this index.
Regenerate with `node scripts/check-feature-map.mjs --write`.

Mobile `testIds` are keys from `src/QueenZone.Mobile/src/test/testIds.ts`; `flows` are Maestro paths.
Web `selectors` map stable `#id` or `[data-testid="value"]` locators in sources or Pages/Shared.
Web entries with no mapped identifiers require `selectorsReason`: explain role/text locators,
a mapping gap, or handler/redirect behaviour. Empty selectors do not imply missing tests.
Prefer role and text locators for clear headings and links; add identifiers only for fragile locators.
`specs` links test files; it does not certify coverage. `--write` only regenerates this index.

The [browser route inventory](browser-routes.json) maps page templates to exact NUnit cases.
Run `node scripts/check-feature-map.mjs --routes` to report gaps and check route changes.
See [browser coverage](../architecture/testing-policy.md#browser-route-coverage) for the discovery check.

Admin entries require `signIn: "admin"`, at least one spec, and an `admin` block with
`actions` (handler names without OnPost/Async; plain OnPost is Post), `verification`
(none, confirm-only or fixture-record), `externalEffects`, `getWrites`, and optional `notes`.
Proof uses a local Testing host with `X-Test-User-Email: admin@test.local` on `127.0.0.1` only.
The following pages require confirm-only verification:
- `Pages/Admin/NewsDiscovery/**` — AI and editorial side effects
- `Pages/Admin/Search/Index.cshtml` — Search index rebuild
- `Pages/Admin/Photos/Action.cshtml` — Thumbnail regeneration
- `Pages/Admin/Crosswords/Index.cshtml` — Bulk publish
- `Pages/Admin/Members/Action.cshtml` — Suspend or bulk hide
- `Pages/Admin/Members/ForumAuthorAction.cshtml` — Suspend or bulk hide
- `Pages/Admin/ReviewerAccounts/**` — Password changes

## Mobile

### home

- `mobile.home.home` — Home (HomeStack/Home)
- `mobile.home.quote` — Quote (HomeStack/Quote)

### news

- `mobile.news.index` — News index (NewsStack/NewsIndex)
- `mobile.news.story` — News story (HomeStack/Story, NewsStack/Story)
- `mobile.news.suggest` — Suggest news (HomeStack/SuggestNews)

### photos

- `mobile.photos.category` — Photo collection (PhotosStack/PhotoCategory)
- `mobile.photos.index` — Photography index (PhotosStack/PhotoIndex)
- `mobile.photos.submit` — Submit a photo (PhotosStack/PhotoSubmit)
- `mobile.photos.viewer` — Photo viewer (PhotosStack/PhotoViewer)

### archive

- `mobile.archive.about` — About the archive (ArchiveStack/AboutArchive)
- `mobile.archive.album` — Album (ArchiveStack/Album)
- `mobile.archive.articles` — Articles index (ArchiveStack/Articles)
- `mobile.archive.biography` — Biography (ArchiveStack/Biography)
- `mobile.archive.biographyChapter` — Biography chapter (ArchiveStack/BiographyChapter)
- `mobile.archive.discography` — Discography (ArchiveStack/Discography)
- `mobile.archive.fanPerformanceDetail` — Fan performance (ArchiveStack/FanPerformanceDetail)
- `mobile.archive.fanPerformanceDownloads` — Fan performance downloads (ArchiveStack/FanPerformanceDownloads)
- `mobile.archive.fanPerformances` — Fan performances (ArchiveStack/FanPerformances)
- `mobile.archive.fanPerformanceSubmit` — Submit a fan performance (ArchiveStack/FanPerformanceSubmit)
- `mobile.archive.freddieTribute` — Freddie Tribute (ArchiveStack/FreddieTribute)
- `mobile.archive.hub` — Archive hub (ArchiveStack/ArchiveHub)
- `mobile.archive.quizLeaderboard` — Quiz leaderboard (ArchiveStack/QuizLeaderboard)
- `mobile.archive.quizList` — Quiz list (ArchiveStack/QuizList)
- `mobile.archive.quizPlay` — Quiz play (ArchiveStack/QuizPlay)
- `mobile.archive.quizSprint` — Quiz Sprint (ArchiveStack/QuizSprint)
- `mobile.archive.quizSprintLeaderboard` — Quiz Sprint leaderboard (ArchiveStack/QuizSprintLeaderboard)
- `mobile.archive.search` — Search (HomeStack/Search, NewsStack/Search, PhotosStack/Search, ArchiveStack/Search, ForumStack/Search)
- `mobile.archive.song` — Song (ArchiveStack/Song)
- `mobile.archive.story` — Archive article (ArchiveStack/Story)
- `mobile.archive.timeline` — Timeline (ArchiveStack/Timeline)
- `mobile.archive.timelineEvent` — Timeline event (ArchiveStack/TimelineEvent)
- `mobile.archive.trivia` — Trivia (ArchiveStack/Trivia)
- `mobile.crosswords.leaderboard` — Crossword leaderboard (ArchiveStack/CrosswordLeaderboard)
- `mobile.crosswords.list` — Crossword list (ArchiveStack/CrosswordList)
- `mobile.crosswords.play` — Crossword play (ArchiveStack/CrosswordPlay)

### forum

- `mobile.forum.category` — Forum board (ForumStack/Category)
- `mobile.forum.composer` — Forum composer (ForumStack/Composer)
- `mobile.forum.index` — Forum index (ForumStack/ForumIndex)
- `mobile.forum.report` — Report a post (ForumStack/ForumReport)
- `mobile.forum.thread` — Forum thread (ForumStack/Thread)

### account

- `mobile.account.analytics` — Analytics preferences (HomeStack/AnalyticsSettings)
- `mobile.account.appearance` — Appearance (HomeStack/Appearance)
- `mobile.account.contact` — Contact (HomeStack/Contact)
- `mobile.account.delete` — Delete account (HomeStack/DeleteAccount)
- `mobile.account.preferences` — Account and local preferences (HomeStack/Settings/Appearance/DeleteAccount)
- `mobile.account.profile` — Profile (HomeStack/Profile)
- `mobile.account.saved` — Library (HomeStack/SavedList)
- `mobile.account.settings` — Settings (HomeStack/Settings)
- `mobile.account.submissions` — My submissions (HomeStack/MySubmissions)
- `mobile.crosswords.history` — My crosswords (HomeStack/MyCrosswords)

### messages

- `mobile.messages.archived` — Archived messages (HomeStack/Archived)
- `mobile.messages.compose` — New message (HomeStack/ComposeMessage)
- `mobile.messages.conversation` — Conversation (HomeStack/Conversation)
- `mobile.messages.inbox` — Messages inbox (HomeStack/Inbox)

### auth

- `mobile.auth.signIn` — Sign in (RootStack/SignIn)

## Web

### home

- `web.home.index` — Homepage (Pages/Index.cshtml — /)

### news

- `web.news.detail` — News article (Pages/News/Detail.cshtml — /news/{id}/{slug})
- `web.news.index` — News archive (Pages/News/Index.cshtml — /news)
- `web.news.page` — News archive page (Pages/News/Page.cshtml — /news/page/{pageNumber})
- `web.news.search` — News search (Pages/News/Search.cshtml — /news/search)
- `web.news.submit` — Suggest news (Pages/Submit/News.cshtml — /submit/news)
- `web.news.submitConfirmation` — News suggestion confirmation (Pages/Submit/NewsConfirmation.cshtml — /submit/news/confirmation)

### photos

- `web.photos.category` — Photo collection (Pages/Photography/Category.cshtml — /photography/{slug})
- `web.photos.categoryPage` — Photo collection page (Pages/Photography/CategoryPage.cshtml — /photography/{slug}/page/{pageNumber})
- `web.photos.detail` — Photograph (Pages/Photography/Detail.cshtml — /photography/{slug}/{picId})
- `web.photos.index` — Photography (Pages/Photography/Index.cshtml — /photography)
- `web.photos.submit` — Submit a photo (Pages/Submit/Photo.cshtml — /submit/photo)
- `web.photos.submitConfirmation` — Photo submission confirmation (Pages/Submit/PhotoConfirmation.cshtml — /submit/photo/confirmation/{id})
- `web.photos.suggestCorrection` — Suggest a photo correction (Pages/Submit/PhotoCorrection.cshtml — /submit/photo-correction/{picId})
- `web.photos.suggestCorrectionConfirmation` — Photo correction confirmation (Pages/Submit/PhotoCorrectionConfirmation.cshtml — /submit/photo-correction/confirmation/{id})

### archive

- `web.archive.album` — Album (Pages/Discography/Album.cshtml — /discography/albums/{id}/{slug})
- `web.archive.articleDetail` — Archive article (Pages/Articles/Detail.cshtml — /articles/{id}/{slug})
- `web.archive.articles` — Articles (Pages/Articles/Index.cshtml — /articles)
- `web.archive.articleSample` — Sample article holding page (Pages/Article.cshtml — /article)
- `web.archive.articlesPage` — Articles page (Pages/Articles/Page.cshtml — /articles/page/{pageNumber})
- `web.archive.biography` — Biography (Pages/Biography/Index.cshtml — /biography)
- `web.archive.biographyDetail` — Biography chapter (Pages/Biography/Detail.cshtml — /biography/{id}/{slug})
- `web.archive.communityArticle` — Community article (Pages/Articles/CommunityDetail.cshtml — /articles/{slug})
- `web.archive.discography` — Discography (Pages/Discography/Index.cshtml — /discography)
- `web.archive.fanPerformanceReport` — Report a fan performance (Pages/FanPerformances/Report.cshtml — /fan-performances/{id}/report)
- `web.archive.fanPerformances` — Fan performances (Pages/FanPerformances/Index.cshtml — /fan-performances)
- `web.archive.fanPerformancesPage` — Fan performances page (Pages/FanPerformances/Page.cshtml — /fan-performances/page/{pageNumber})
- `web.archive.following` — Following feed (Pages/Following.cshtml — /following)
- `web.archive.freddieTribute` — Freddie Tribute (Pages/FreddieTribute/Index.cshtml — /freddie-mercury-tribute)
- `web.archive.freddieTributePage` — Freddie Tribute page (Pages/FreddieTribute/Page.cshtml — /freddie-mercury-tribute/page/{pageNumber})
- `web.archive.quizLeaderboard` — Quiz leaderboard (Pages/Quizzes/Leaderboard.cshtml — /quizzes/leaderboard)
- `web.archive.quizPlay` — Quiz play (Pages/Quizzes/Play.cshtml — /quizzes/{id})
- `web.archive.quizSprint` — Quiz Sprint (Pages/Quizzes/Sprint.cshtml — /quizzes/sprint)
- `web.archive.quizzes` — Quizzes (Pages/Quizzes/Index.cshtml — /quizzes)
- `web.archive.rareDiscography` — Rare discography (Pages/Discography/RareDiscography.cshtml — /discography/rare-discography)
- `web.archive.search` — Search the archive (Pages/Search.cshtml — /search)
- `web.archive.song` — Song (Pages/Songs/Detail.cshtml — /songs/{slug})
- `web.archive.songs` — Songs (Pages/Songs/Index.cshtml — /songs)
- `web.archive.submitArticle` — Submit an article (Pages/Submit/Article.cshtml — /submit/article/{id?})
- `web.archive.submitArticleConfirmation` — Article submission confirmation (Pages/Submit/ArticleConfirmation.cshtml — /submit/article/confirmation/{id})
- `web.archive.submitFanPerformance` — Submit a fan performance (Pages/Submit/FanPerformance.cshtml — /submit/fan-performance)
- `web.archive.submitFanPerformanceConfirmation` — Fan performance confirmation (Pages/Submit/FanPerformanceConfirmation.cshtml — /submit/fan-performance/confirmation/{id})
- `web.archive.submitQuiz` — Submit a quiz question (Pages/Submit/QuizQuestion.cshtml — /submit/quiz-question)
- `web.archive.submitQuizConfirmation` — Quiz question confirmation (Pages/Submit/QuizQuestionConfirmation.cshtml — /submit/quiz-question/confirmation/{id})
- `web.archive.submitTrivia` — Submit trivia (Pages/Submit/Trivia.cshtml — /submit/trivia)
- `web.archive.submitTriviaConfirmation` — Trivia submission confirmation (Pages/Submit/TriviaConfirmation.cshtml — /submit/trivia/confirmation/{id})
- `web.archive.timeline` — Timeline (Pages/Timeline/Index.cshtml — /timeline)
- `web.archive.trivia` — Trivia (Pages/Trivia/Index.cshtml — /trivia)
- `web.crosswords.leaderboard` — Crossword leaderboard (Pages/Crosswords/Leaderboard.cshtml — /crosswords/meet-the-band/leaderboard)
- `web.crosswords.list` — Crossword list (Pages/Crosswords/Index.cshtml — /crosswords)
- `web.crosswords.play` — Crossword play (Pages/Crosswords/Play.cshtml — /crosswords/meet-the-band)

### forum

- `web.forum.archiveAuthor` — Archive author (Pages/Forum/ArchiveAuthor.cshtml — /forum/archive-authors/{legacyUserId})
- `web.forum.block` — Block a member (Pages/Forum/Block.cshtml — /forum/post/{postId}/block)
- `web.forum.category` — Forum board (Pages/Forum/Category.cshtml — /forum/{id}/{slug})
- `web.forum.categoryPage` — Forum board page (Pages/Forum/CategoryPage.cshtml — /forum/{id}/{slug}/page/{pageNumber})
- `web.forum.editPost` — Edit post (Pages/Forum/EditPost.cshtml — /forum/post/{postId}/edit)
- `web.forum.hideAuthor` — Hide author (Pages/Forum/HideAuthor.cshtml — /forum/post/{postId}/hide-author)
- `web.forum.index` — Forum (Pages/Forum.cshtml — /forum)
- `web.forum.legacyPostRedirect` — Legacy forum link redirect (Pages/Forum/LegacyPostRedirect.cshtml — /forum/goto/{legacyPostId})
- `web.forum.newThread` — New thread (Pages/Forum/NewThread.cshtml — /forum/c/{categorySlug}/new-thread)
- `web.forum.report` — Report a post (Pages/Forum/Report.cshtml — /forum/post/{postId}/report)
- `web.forum.topic` — Forum topic (Pages/Forum/Topic.cshtml — /forum/topic/{topicId}/{slug})
- `web.forum.topicPage` — Forum topic page (Pages/Forum/TopicPage.cshtml — /forum/topic/{topicId}/{slug}/page/{pageNumber})
- `web.forum.youtube` — Forum YouTube cards (Pages/Forum/Topic.cshtml — /forum/topic/1029/archive-sample-thread-1029)

### account

- `web.account.dataDeletion` — Data deletion (Pages/DataDeletion.cshtml — /data-deletion)
- `web.account.delete` — Delete account (Pages/Account/Delete.cshtml — /account/delete)
- `web.account.deletionRequested` — Deletion requested (Pages/Account/DeletionRequested.cshtml — /account/deletion-requested)
- `web.account.deletionStatus` — Deletion status (Pages/Account/DeletionStatus.cshtml — /account/deletion-status)
- `web.account.profile` — Member profile (Pages/Members/Profile.cshtml — /members/{memberId})
- `web.account.settings` — Account settings (Pages/Account/Settings.cshtml — /account/settings)
- `web.account.submissions` — My submissions (Pages/Account/MySubmissions.cshtml — /account/my-submissions)
- `web.crosswords.history` — My crosswords (Pages/Account/Crosswords.cshtml — /account/crosswords)

### messages

- `web.messages.archived` — Archived messages (Pages/Messages/Archived.cshtml — /messages/archived)
- `web.messages.compose` — Compose message (Pages/Messages/Compose.cshtml — /messages/compose)
- `web.messages.conversation` — Conversation (Pages/Messages/Conversation.cshtml — /messages/{conversationId})
- `web.messages.inbox` — Messages (Pages/Messages/Index.cshtml — /messages)

### auth

- `web.auth.externalLogin` — External login (Pages/Account/ExternalLogin.cshtml — /account/external-login)
- `web.auth.externalLoginCallback` — External login callback (Pages/Account/ExternalLoginCallback.cshtml — /account/external-login-callback)
- `web.auth.linkExternalLogin` — Link external login (Pages/Account/LinkExternalLogin.cshtml — /account/link-external-login)
- `web.auth.login` — Sign in (Pages/Account/Login.cshtml — /account/login)
- `web.auth.logout` — Sign out (Pages/Account/Logout.cshtml — /account/logout)

### static

- `web.static.about` — About (Pages/About.cshtml — /about)
- `web.static.appearance` — Appearance (Pages/Appearance.cshtml — /appearance)
- `web.static.contact` — Contact (Pages/Help/Index.cshtml — /contact)
- `web.static.contactConfirmation` — Contact confirmation (Pages/Help/Confirmation.cshtml — /contact/confirmation)
- `web.static.error` — Error (Pages/Error.cshtml — /error/{statusCode?})
- `web.static.helpRedirect` — Legacy help redirect (Pages/Help/LegacyRedirect.cshtml — /help/{*path})
- `web.static.links` — Links (Pages/Links.cshtml — /links)
- `web.static.mobileApps` — Mobile apps (Pages/MobileApps.cshtml — /mobile-apps)
- `web.static.notFound` — Not found (Pages/NotFound.cshtml — /404)
- `web.static.privacy` — Privacy (Pages/Privacy.cshtml — /privacy)
- `web.static.terms` — Terms (Pages/Terms.cshtml — /terms)

### admin

- `web.admin.crosswords.edit` — Admin crossword edit (Pages/Admin/Crosswords/Edit.cshtml — /admin/crosswords/{id:guid}/edit)
- `web.admin.crosswords.editor` — Admin crossword editor (Pages/Admin/Crosswords/New.cshtml — /admin/crosswords/new)
- `web.admin.crosswords.index` — Admin crossword index (Pages/Admin/Crosswords/Index.cshtml — /admin/crosswords)
- `web.admin.crosswords.preview` — Admin crossword preview (Pages/Admin/Crosswords/Preview.cshtml — /admin/crosswords/{id:guid}/preview)
- `web.admin.discovery.action` — Discovery review actions (Pages/Admin/NewsDiscovery/Action.cshtml — /admin/news-discovery)
- `web.admin.discovery.edit` — Inspect generated draft (Pages/Admin/NewsDiscovery/EditDraft.cshtml — /admin/news-discovery/{id:int}/edit-draft)
- `web.admin.discovery.guidance` — News agent editorial guidance (Pages/Admin/NewsDiscovery/PromptSettings.cshtml — /admin/news-discovery/prompt-settings)
- `web.admin.discovery.queue` — News discovery queue (Pages/Admin/NewsDiscovery/Index.cshtml — /admin/news-discovery)
- `web.admin.discovery.review` — Review a discovery candidate (Pages/Admin/NewsDiscovery/Review.cshtml — /admin/news-discovery/{id:int})
- `web.admin.fanPerformanceReports.action` — Admin fan performance reports action (Pages/Admin/FanPerformanceReports/Action.cshtml — /admin/fan-performance-reports/{id:guid})
- `web.admin.fanPerformanceReports.detail` — Admin fan performance reports detail (Pages/Admin/FanPerformanceReports/Detail.cshtml — /admin/fan-performance-reports/{id:guid})
- `web.admin.fanPerformanceReports.index` — Admin fan performance reports index (Pages/Admin/FanPerformanceReports/Index.cshtml — /admin/fan-performance-reports)
- `web.admin.fanPerformanceSubmissions.action` — Admin fan performance submissions action (Pages/Admin/FanPerformanceSubmissions/Action.cshtml — /admin/fan-performance-submissions/{id:guid})
- `web.admin.fanPerformanceSubmissions.detail` — Admin fan performance submissions detail (Pages/Admin/FanPerformanceSubmissions/Detail.cshtml — /admin/fan-performance-submissions/{id:guid})
- `web.admin.fanPerformanceSubmissions.index` — Admin fan performance submissions index (Pages/Admin/FanPerformanceSubmissions/Index.cshtml — /admin/fan-performance-submissions)
- `web.admin.forumModeration.action` — Admin forum moderation action (Pages/Admin/Forum/Moderation/Action.cshtml — /admin/forum/moderation)
- `web.admin.forumModeration.index` — Admin forum moderation (Pages/Admin/Forum/Moderation/Index.cshtml — /admin/forum/moderation)
- `web.admin.forumModeration.reinstate` — Admin forum moderation reinstate (Pages/Admin/Forum/Moderation/Reinstate.cshtml — /admin/forum/moderation)
- `web.admin.forumReports.action` — Admin forum reports action (Pages/Admin/ForumReports/Action.cshtml — /admin/forum-reports/{id:guid})
- `web.admin.forumReports.detail` — Admin forum reports detail (Pages/Admin/ForumReports/Detail.cshtml — /admin/forum-reports/{id:guid})
- `web.admin.forumReports.index` — Admin forum reports index (Pages/Admin/ForumReports/Index.cshtml — /admin/forum-reports)
- `web.admin.freddieTributes.action` — Admin tribute moderation (Pages/Admin/FreddieTributes/Action.cshtml — /admin/freddie-tributes)
- `web.admin.freddieTributes.index` — Admin Freddie tributes (Pages/Admin/FreddieTributes/Index.cshtml — /admin/freddie-tributes)
- `web.admin.helpRequests.action` — Admin help requests action (Pages/Admin/HelpRequests/Action.cshtml — /admin/help/{id:guid})
- `web.admin.helpRequests.detail` — Admin help requests detail (Pages/Admin/HelpRequests/Detail.cshtml — /admin/help/{id:guid})
- `web.admin.helpRequests.index` — Admin help requests index (Pages/Admin/HelpRequests/Index.cshtml — /admin/help)
- `web.admin.index` — Admin dashboard (Pages/Admin/Index.cshtml — /admin)
- `web.admin.members.action` — Admin member actions (confirmation surface) (Pages/Admin/Members/Action.cshtml — /admin/members/{id:guid})
- `web.admin.members.detail` — Admin member review (Pages/Admin/Members/Detail.cshtml — /admin/members/{id:guid})
- `web.admin.members.forumAuthorAction` — Admin legacy author actions (confirmation surface) (Pages/Admin/Members/ForumAuthorAction.cshtml — /admin/members)
- `web.admin.members.index` — Admin members (Pages/Admin/Members/Index.cshtml — /admin/members)
- `web.admin.newsSuggestions.action` — Admin news suggestions action (Pages/Admin/NewsSuggestions/Action.cshtml — /admin/news-suggestions/{id:guid})
- `web.admin.newsSuggestions.detail` — Admin news suggestions detail (Pages/Admin/NewsSuggestions/Detail.cshtml — /admin/news-suggestions/{id:guid})
- `web.admin.newsSuggestions.index` — Admin news suggestions index (Pages/Admin/NewsSuggestions/Index.cshtml — /admin/news-suggestions)
- `web.admin.photoCorrections.action` — Admin photo corrections action (Pages/Admin/PhotoCorrections/Action.cshtml — /admin/photo-corrections/{id:guid})
- `web.admin.photoCorrections.detail` — Admin photo corrections detail (Pages/Admin/PhotoCorrections/Detail.cshtml — /admin/photo-corrections/{id:guid})
- `web.admin.photoCorrections.index` — Admin photo corrections index (Pages/Admin/PhotoCorrections/Index.cshtml — /admin/photo-corrections)
- `web.admin.photoSubmissions.action` — Admin photo submissions action (Pages/Admin/PhotoSubmissions/Action.cshtml — /admin/photo-submissions/{id:guid})
- `web.admin.photoSubmissions.detail` — Admin photo submissions detail (Pages/Admin/PhotoSubmissions/Detail.cshtml — /admin/photo-submissions/{id:guid})
- `web.admin.photoSubmissions.index` — Admin photo submissions index (Pages/Admin/PhotoSubmissions/Index.cshtml — /admin/photo-submissions)
- `web.admin.polls.create` — Create a home poll (Pages/Admin/Polls/New.cshtml — /admin/polls/new)
- `web.admin.polls.edit` — Edit a home poll (Pages/Admin/Polls/Edit.cshtml — /admin/polls/{id:guid}/edit)
- `web.admin.polls.list` — Home poll administration (Pages/Admin/Polls/Index.cshtml — /admin/polls)
- `web.admin.polls.update` — Save a home poll (Pages/Admin/Polls/EditPost.cshtml — /admin/polls)
- `web.admin.privateMessages.action` — Admin private messages action (Pages/Admin/PrivateMessages/Action.cshtml — /admin/private-messages/{id:guid})
- `web.admin.privateMessages.detail` — Admin private messages detail (Pages/Admin/PrivateMessages/Detail.cshtml — /admin/private-messages/{id:guid})
- `web.admin.privateMessages.index` — Admin private messages index (Pages/Admin/PrivateMessages/Index.cshtml — /admin/private-messages)
- `web.admin.quizQuestionSubmissions.action` — Admin quiz question submissions action (Pages/Admin/QuizQuestionSubmissions/Action.cshtml — /admin/quiz-question-submissions/{id:guid})
- `web.admin.quizQuestionSubmissions.detail` — Admin quiz question submissions detail (Pages/Admin/QuizQuestionSubmissions/Detail.cshtml — /admin/quiz-question-submissions/{id:guid})
- `web.admin.quizQuestionSubmissions.index` — Admin quiz question submissions index (Pages/Admin/QuizQuestionSubmissions/Index.cshtml — /admin/quiz-question-submissions)
- `web.admin.reviewers.edit` — Review password sign-in (Pages/Admin/ReviewerAccounts/Edit.cshtml — /admin/reviewer-accounts/{id:guid})
- `web.admin.reviewers.list` — Reviewer password accounts (Pages/Admin/ReviewerAccounts/Index.cshtml — /admin/reviewer-accounts)
- `web.admin.search` — Admin search index (Pages/Admin/Search/Index.cshtml — /admin/search)
- `web.admin.triviaSubmissions.action` — Admin trivia submissions action (Pages/Admin/TriviaSubmissions/Action.cshtml — /admin/trivia-submissions/{id:guid})
- `web.admin.triviaSubmissions.detail` — Admin trivia submissions detail (Pages/Admin/TriviaSubmissions/Detail.cshtml — /admin/trivia-submissions/{id:guid})
- `web.admin.triviaSubmissions.index` — Admin trivia submissions index (Pages/Admin/TriviaSubmissions/Index.cshtml — /admin/trivia-submissions)

## Excluded

_None._

## Pending admin areas (ceiling 14)

- `Pages/Admin/Articles/**`
- `Pages/Admin/Biography/**`
- `Pages/Admin/Crosswords/Import.cshtml`
- `Pages/Admin/Discography/**`
- `Pages/Admin/News/**`
- `Pages/Admin/Photos/**`
- `Pages/Admin/Quizzes/**`
- `Pages/Admin/Quotes/**`
- `Pages/Admin/Timeline/**`
- `Pages/Admin/Trivia/**`

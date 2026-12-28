## [6.12.2](https://github.com/AtomiCloud/nix-registry/compare/v6.12.1...v6.12.2) (2026-12-28)


### 🐛 Bug Fixes 🐛

* **dncheck:** an assembly says that a project has code ([d55dd5c](https://github.com/AtomiCloud/nix-registry/commit/d55dd5cf1ae1751d2d6210a91300d68a67b9825c))
* **dncheck:** count what a container finds in an assembly as created ([ddf337c](https://github.com/AtomiCloud/nix-registry/commit/ddf337c72d4f465721fc58ce1fda2accf4fa4cd2))
* **dncheck:** keep every member of a COM interface ([0e143de](https://github.com/AtomiCloud/nix-registry/commit/0e143de00c7281619b99a22ae544f15012b06de9))
* **dncheck:** only the Invoke of .NET, and what a solution hands on ([c2c8450](https://github.com/AtomiCloud/nix-registry/commit/c2c8450a0b9b523d4fe5e74b9a2f39461986b9ca))
* **dncheck:** pass over a project that compiles nothing ([14a1f4c](https://github.com/AtomiCloud/nix-registry/commit/14a1f4c402db33dc9bbf4c30822aca157dfa1ec9))
* **dncheck:** prove that a project compiles nothing ([9663996](https://github.com/AtomiCloud/nix-registry/commit/966399638e03f238432b1b5d7a9dfc4d84fb6114))
* **dncheck:** what goes into MethodInfo.Invoke is not JSON ([cc7221e](https://github.com/AtomiCloud/nix-registry/commit/cc7221e3021c467aee16383c67c1a3cead2a2a8b))


### Documentation Updates

* **dncheck:** say what is passed over and what Invoke hides ([2dd4479](https://github.com/AtomiCloud/nix-registry/commit/2dd44794de180a409129729147f3fc17433fd38c))

## [6.12.1](https://github.com/AtomiCloud/nix-registry/compare/v6.12.0...v6.12.1) (2026-12-27)


### 🐛 Bug Fixes 🐛

* **dncheck:** leave unused operators and abstract-again members alone ([5e8ed3f](https://github.com/AtomiCloud/nix-registry/commit/5e8ed3f6b906db2b85a632d42feebbc752e3fbff))
* **dncheck:** see what an implementation does with a parameter ([8cdd15d](https://github.com/AtomiCloud/nix-registry/commit/8cdd15d3acbacd33f6b5083970b2ed0e6dc8051e))

## [6.12.0](https://github.com/AtomiCloud/nix-registry/compare/v6.11.0...v6.12.0) (2026-12-27)


### 🐛 Bug Fixes 🐛

* **dncheck:** count an import file's property once for all its pages ([d74c437](https://github.com/AtomiCloud/nix-registry/commit/d74c4377e9ff1e9c5a9209bd5e4492b6fdfb1f55))
* **dncheck:** do not fail at `Keys.Contains`, and say when dncheck fails ([769db5a](https://github.com/AtomiCloud/nix-registry/commit/769db5a935aa4ae47255a70d916bd6a0b654204a))
* **dncheck:** do not take the name on a logger for an object ([91f7f16](https://github.com/AtomiCloud/nix-registry/commit/91f7f16bfc60ebdc916be266a478358d56694cf5))
* **dncheck:** follow a row through every pattern that names it ([548cbb8](https://github.com/AtomiCloud/nix-registry/commit/548cbb81d19d4eca04f4f7b5efd8692df025f763))
* **dncheck:** see classes that a search finds, and objects in a bag ([e697726](https://github.com/AtomiCloud/nix-registry/commit/e697726c5af0f7f1c171f342f4ac54a849185916))
* **dncheck:** see classes that the program finds by reflection ([3a89890](https://github.com/AtomiCloud/nix-registry/commit/3a898901a7579012bce5ee159df02e1402ba3563))
* **dncheck:** see what our generic code makes, and all that gets wider ([5b0bdec](https://github.com/AtomiCloud/nix-registry/commit/5b0bdec3a55b4a47b4f0a0ade3779d4d69254869))
* **dncheck:** silence what a session stores and a test compares ([e9622d7](https://github.com/AtomiCloud/nix-registry/commit/e9622d7be7f591e33b820f9ef4f2e69f984456b1))
* **dncheck:** silence what is compared, handed on or only told ([d9da98d](https://github.com/AtomiCloud/nix-registry/commit/d9da98d8165f0848ed065dcb835bf6a93a57b874))
* **dncheck:** silence what our code treats as something wider ([a7e4de5](https://github.com/AtomiCloud/nix-registry/commit/a7e4de5ce58423f7408315ab49372eccf9a901b0))


### ✨ New Packages ✨

* **dncheck:** follow a value through generic code of our own ([ab67ce6](https://github.com/AtomiCloud/nix-registry/commit/ab67ce6153b0c25f1fa0f20ef4d796c0e68cf48f))
* **dncheck:** name dead code in .razor and .cshtml files ([d9ab050](https://github.com/AtomiCloud/nix-registry/commit/d9ab050d91c13a2d86f501a9a0fee6e136fcbe54))
* **dncheck:** name the part of a returned tuple that nobody reads ([2d0484b](https://github.com/AtomiCloud/nix-registry/commit/2d0484b4eb43e2aecac4a7b20ec52ecf9986f8d2))
* **dncheck:** name what is only filled, and a needless delegate list ([eb1f87d](https://github.com/AtomiCloud/nix-registry/commit/eb1f87d2c9cb7daf89cf2fd2f58bb5fa055e9f1f))

## [6.11.0](https://github.com/AtomiCloud/nix-registry/compare/v6.10.0...v6.11.0) (2026-12-26)


### 🐛 Bug Fixes 🐛

* **dncheck:** a constructor that a library takes is not dead ([6decfb5](https://github.com/AtomiCloud/nix-registry/commit/6decfb56f9046c3138f2caaf08935bb8456aafe0))
* **dncheck:** a filter asks who else uses the code ([4fca3c4](https://github.com/AtomiCloud/nix-registry/commit/4fca3c4ee2a87c14fd75a6887bb152aeff6bb943))
* **dncheck:** a filter judges only the projects that it names ([547323e](https://github.com/AtomiCloud/nix-registry/commit/547323ee8ef914358f7bb6f7aa2bcf84bad592bb))
* **dncheck:** a reference to a project that is not there is no error ([d602a8c](https://github.com/AtomiCloud/nix-registry/commit/d602a8cb542849e6ffdf5171d411736d2386d5f0))
* **dncheck:** build from nothing where MSBuild makes errors of warnings ([e3fe8fb](https://github.com/AtomiCloud/nix-registry/commit/e3fe8fbd500965819e455e2aa8c744a13a5df458))
* **dncheck:** dead-code rules as JetBrains has them, line by line ([04fb056](https://github.com/AtomiCloud/nix-registry/commit/04fb05631589fe874637edd5e989b670b7ccc3b9))
* **dncheck:** facts count only after the whole build has passed ([91a30c3](https://github.com/AtomiCloud/nix-registry/commit/91a30c3e483adb1619060c5c420cf24ce590c027))
* **dncheck:** four more ways to use code from outside a filter ([53cf996](https://github.com/AtomiCloud/nix-registry/commit/53cf99639db27b1d60f483531d2918b73dad7f69))
* **dncheck:** leave builds alone that a build step starts ([a633165](https://github.com/AtomiCloud/nix-registry/commit/a63316593510e3a475c50f4b9829b97ab79ae900))
* **dncheck:** say when the build of a killed run cannot be judged ([eb198e7](https://github.com/AtomiCloud/nix-registry/commit/eb198e7957983167bfe34318fbfcad110e9b6085))
* **dncheck:** test frameworks and deserializers hide no unread property ([8935135](https://github.com/AtomiCloud/nix-registry/commit/89351359dab4e5f2d53f45417c55a8ff82692d6f))
* **dncheck:** the build of a killed run can end while it is looked at ([947d3df](https://github.com/AtomiCloud/nix-registry/commit/947d3df15c0d50e4b8facdf9229fa8c6477c796b))
* **dncheck:** the random test allows fewer errors of a red build ([9ff6f6f](https://github.com/AtomiCloud/nix-registry/commit/9ff6f6ffc885d5dee315ff6c367fe8ac21f6e3b3))
* **dncheck:** wait for the build of a run that was killed ([198ad7f](https://github.com/AtomiCloud/nix-registry/commit/198ad7f1815f9a8aa55ddbe86fcefe27ae03aa7c))


### ✨ New Packages ✨

* **dncheck:** check inside the real build ([daa3151](https://github.com/AtomiCloud/nix-registry/commit/daa31519d9b14753bd38621794fc120195164e37))


### ⬆️ Packages Updated ⬆️

* **dncheck:** neutral name in a test ([8604c39](https://github.com/AtomiCloud/nix-registry/commit/8604c39fca4f10c54f846f503ea94be2f2e3efab))


### Documentation Updates

* **dncheck:** what JetBrains names and dncheck does not, and why ([3ac7459](https://github.com/AtomiCloud/nix-registry/commit/3ac7459638280bd0e15b15ed563924693ffb9e37))

## [6.10.0](https://github.com/AtomiCloud/nix-registry/compare/v6.9.0...v6.10.0) (2026-12-25)


### 🐛 Bug Fixes 🐛

* **drv:** follow interpolations in the no-custom-derivations stripper ([ee367b5](https://github.com/AtomiCloud/nix-registry/commit/ee367b510704ba2db6db6de49f6e6e1cb8ec93fb))


### ✨ New Packages ✨

* export Bun 1.4.4 from a pinned nixpkgs commit ([467e73f](https://github.com/AtomiCloud/nix-registry/commit/467e73fa7d863b070e26195459271c8671d793c8))

## [6.9.0](https://github.com/AtomiCloud/nix-registry/compare/v6.8.0...v6.9.0) (2026-12-23)


### ⬆️ Packages Updated ⬆️

* **patch:** bump go to 1.26.12 ([263c0be](https://github.com/AtomiCloud/nix-registry/commit/263c0be54f6711550778b6ae09b0dbcac84e3c6f))


### Documentation Updates

* three read-only checks for a slow attic origin ([b365f0d](https://github.com/AtomiCloud/nix-registry/commit/b365f0de4d619508826d19cf1b85e646cb2fbd47))

## [6.8.0](https://github.com/AtomiCloud/nix-registry/compare/v6.7.0...v6.8.0) (2026-12-23)


### ⬆️ Packages Updated ⬆️

* **dotnetlint:** batch only when the solution matches the folder ([fd7bcaf](https://github.com/AtomiCloud/nix-registry/commit/fd7bcaff90897aea4d9e824fdec3afb3443d0bcb))
* **dn-inspect:** keep SDK analyzers out of ReSharper's host ([9bd8191](https://github.com/AtomiCloud/nix-registry/commit/9bd81910f0544014e9b432e3e2d5b7618a9f5cb9))
* **dotnetlint:** pass project paths with a leading dot-slash ([7859239](https://github.com/AtomiCloud/nix-registry/commit/78592397cd2b00e51177ba2a0c1ee760f605c805))

## [6.7.0](https://github.com/AtomiCloud/nix-registry/compare/v6.6.0...v6.7.0) (2026-11-21)


### ⬆️ Packages Updated ⬆️

* **obs:** absolute selected-folder skip, merged port docs ([4470d04](https://github.com/AtomiCloud/nix-registry/commit/4470d0409adf3d0e3bf621755e7d2001f51cb18a))
* **obs:** bound manifests and preserve service root defaults ([b2076b8](https://github.com/AtomiCloud/nix-registry/commit/b2076b87a4a11686adf647dec2540da6ab1e848b))
* **obs:** close release review gaps in feature scopes ([f2e27a5](https://github.com/AtomiCloud/nix-registry/commit/f2e27a5ec897171f085aa8a10045aab706f048ef))
* **obs:** close source export and project scope gaps ([7120575](https://github.com/AtomiCloud/nix-registry/commit/7120575d1fbaaa642a730b73b7eb30892bb6759a))
* **obs:** comment-only first document test for looksFlat ([c9d68fa](https://github.com/AtomiCloud/nix-registry/commit/c9d68fa7efcc7aa4f300b3d1343d44ce39c8f360))
* **obs:** document the full obs.yaml lookup, pin inherited naming ([54364cb](https://github.com/AtomiCloud/nix-registry/commit/54364cb7221d572b31e8bd324e56d1bf95712fa3))
* **obs:** enforce resolved destination and identity rules ([4b45f47](https://github.com/AtomiCloud/nix-registry/commit/4b45f478434405f3875aaa6dd8fbe363f5a6a321))
* **obs:** fit the feature fixtures to part A, pin the selected folder ([78edaeb](https://github.com/AtomiCloud/nix-registry/commit/78edaeba3952b3f31852e8ad865263ef0d738982))
* **obs:** fix the layout cases of tests/flat.sh ([a873878](https://github.com/AtomiCloud/nix-registry/commit/a87387815c3dc3793f60dff7cc7ca81b32e43d6b))
* **obs:** flat identity follows the --all scope root ([6d7243e](https://github.com/AtomiCloud/nix-registry/commit/6d7243ebcb828f2e518e5f301f22157ea9e0330e))
* **obs:** flat tier platform in both layouts ([1ca6a6a](https://github.com/AtomiCloud/nix-registry/commit/1ca6a6a10d9bd17cb776c1e50967b331a3b71f2f))
* **obs:** follow retained group keys, comment-header tiers ([9beff82](https://github.com/AtomiCloud/nix-registry/commit/9beff821c54534ac3632f498c5408df704820fce))
* **obs:** honor selected languages during gen preflight ([9c2c61f](https://github.com/AtomiCloud/nix-registry/commit/9c2c61f17c28143300b98508b0e28addf072f468))
* **obs:** identity names the real obs.yaml, decoys on the path ([07feeb3](https://github.com/AtomiCloud/nix-registry/commit/07feeb3d5f81a4554651d14de78668a6913c62f0))
* **obs:** include the home boundary in source exports ([60f3b90](https://github.com/AtomiCloud/nix-registry/commit/60f3b9010eb8ff1d850ae63569b81441a8443e8b))
* **obs:** keep merged-port refusals nonthrowing ([a504b0f](https://github.com/AtomiCloud/nix-registry/commit/a504b0f7c195d62e167f29ee5265e67f2ecc42b4))
* **obs:** keep obs.yaml in the repo, scan a root named observability ([6595ed1](https://github.com/AtomiCloud/nix-registry/commit/6595ed1b6ee624690efe2bd5fb8d9dbc4f1b2d89))
* **obs:** keep one filtered scope for repository commands ([79f0b03](https://github.com/AtomiCloud/nix-registry/commit/79f0b03224ef60b5a3d5c7db995e5d05b0a23e07))
* **obs:** keep registration ids stable without Git ([2c344c0](https://github.com/AtomiCloud/nix-registry/commit/2c344c0601d96389293a55cdf4bb1bcb7a12d57a))
* **obs:** layout (i) inherited obs.yaml without platform ([b8082a1](https://github.com/AtomiCloud/nix-registry/commit/b8082a1bc8239908cfc5267acdbc6b43ed1bba8e))
* **obs:** lenient names, no copies, repo-only obs.yaml and aliases ([1092f09](https://github.com/AtomiCloud/nix-registry/commit/1092f0988f9bab4e519b7c2e4d37ea585a05778f))
* **obs:** live-recorded targets match the sandbox ports ([38ff1f3](https://github.com/AtomiCloud/nix-registry/commit/38ff1f39d940af195252a2d8b013415f24b402a1))
* **obs:** make orphan cleanup conservative and scoped ([0ac5d0b](https://github.com/AtomiCloud/nix-registry/commit/0ac5d0b2d9f5113ba36e7e5cd234a2905cbf1a7f))
* **obs:** match MSBuild compile item import order ([55b947f](https://github.com/AtomiCloud/nix-registry/commit/55b947fa3f0639b239a57ad7cfb05686f1782764))
* **obs:** merge feature signal tables at boot ([a4e5dcb](https://github.com/AtomiCloud/nix-registry/commit/a4e5dcbf05a2850bfb498a938d32e2f86055e693))
* **obs:** obs live says it sends only GET ([7dbf1d5](https://github.com/AtomiCloud/nix-registry/commit/7dbf1d5a551bb4bc32e653f51724d56d5f1eb4ee))
* **obs:** ok-flat-alert expect works for obs check too ([933e43e](https://github.com/AtomiCloud/nix-registry/commit/933e43ed3197b89b1f91b94bc3e84bf164eb7408))
* **obs:** one alerts/ walk with the repo prune set for every reader ([130bcc0](https://github.com/AtomiCloud/nix-registry/commit/130bcc03951a33e5b5733a76f7f3e4183b34c4c7))
* **obs:** one contract per feature, rule uid and service checks ([ef6a36b](https://github.com/AtomiCloud/nix-registry/commit/ef6a36b231e21cc437588cf2911248a491beaa88))
* **obs:** one copy skip, root charts, obs-contract roots, one note ([f416452](https://github.com/AtomiCloud/nix-registry/commit/f4164529b4ca8390108aa6343458f05f282fc027))
* **obs:** pin the --all scope root call sites in tests/flat.sh ([5126f08](https://github.com/AtomiCloud/nix-registry/commit/5126f08906216d683012bfb55a6d540aaf3fce1c))
* **obs:** pin the Git-root obs.yaml for flat identity ([b3733f8](https://github.com/AtomiCloud/nix-registry/commit/b3733f8ec0f4599bb9d262c7a4601a45b69af666))
* **obs:** preserve repository boundaries in all commands ([4100dbd](https://github.com/AtomiCloud/nix-registry/commit/4100dbdc64d8c9dbaacbf8d4ec50897ebf31a095))
* **obs:** preserve shared outputs and validate namespaces ([1c114d5](https://github.com/AtomiCloud/nix-registry/commit/1c114d5bc646efd2d30851edcbdae2881dcdd47e))
* **obs:** preserve sibling discovery and isolate fixture git ([d66af53](https://github.com/AtomiCloud/nix-registry/commit/d66af53661fc367aae75e0c682dd4a4ddffe10a5))
* **obs:** preserve symlinked project marker behavior ([3c728b7](https://github.com/AtomiCloud/nix-registry/commit/3c728b7530c8b24dba830a1f77adf864604cac4a))
* **obs:** preserve synthetic generator namespace inputs ([4ea778e](https://github.com/AtomiCloud/nix-registry/commit/4ea778ec4af6ccedc26868ca7c6587d1a12a047c))
* **obs:** preserve synthetic namespace paths outside Git ([ce9799b](https://github.com/AtomiCloud/nix-registry/commit/ce9799b510895373119d435acf3536a17337c8bb))
* **obs:** preserve whitespace in git directory paths ([da75ad9](https://github.com/AtomiCloud/nix-registry/commit/da75ad94f86baec12f538defb10c0569b9ef827b))
* **obs:** prune copies inside a feature's alerts/ in the uid scan ([f64bcab](https://github.com/AtomiCloud/nix-registry/commit/f64bcaba2fcc9cbde17a0fb32806419e5a9834c5))
* **obs:** prune ignored folders on entry, drop the README loop ([3a4f66c](https://github.com/AtomiCloud/nix-registry/commit/3a4f66c4b8590f512b7d85e71b5949084dfb12bd))
* **obs:** read flat alert tier files ([0c30da6](https://github.com/AtomiCloud/nix-registry/commit/0c30da6e4ece0fb4234ff4a985afc7e868b0ef52))
* **obs:** read the features' metrics from a folder with no contract ([77bea68](https://github.com/AtomiCloud/nix-registry/commit/77bea68935db933d84c5b94b08bbe7577a7e3b0f))
* **obs:** release obs 0.6.0 ([726863f](https://github.com/AtomiCloud/nix-registry/commit/726863f0980ee5aae84e86a476fc00d76966010d))
* **obs:** report orphans without deleting generated files ([734ccc4](https://github.com/AtomiCloud/nix-registry/commit/734ccc48e1a0a577bde7d86b501c2ae7b1afd716))
* **obs:** resolve output aliases before writing ([2713bde](https://github.com/AtomiCloud/nix-registry/commit/2713bde7aa136af275460884d6807df7735f6014))
* **obs:** resolve project scope before package identity ([ac9a239](https://github.com/AtomiCloud/nix-registry/commit/ac9a2392a7aa99813522d3fd018b5f3f0573b9a7))
* **obs:** retain sibling context when selecting gen targets ([b69f98a](https://github.com/AtomiCloud/nix-registry/commit/b69f98ad6f441abb2df9bc8395a8d5f0ec106074))
* **obs:** review fixes for flat alert tier files ([03f0fe9](https://github.com/AtomiCloud/nix-registry/commit/03f0fe9e5b8255af6c0e7ef43a5043f11744abd5))
* **obs:** scope export checks to topmost project folder ([5730ab3](https://github.com/AtomiCloud/nix-registry/commit/5730ab3011457057b05e1d1fa05b7dc3333c2d5d))
* **obs:** scope export siblings to owning manifests ([f496151](https://github.com/AtomiCloud/nix-registry/commit/f4961518779e117dca29d0cc6560f63a59b9ce7a))
* **obs:** scope feature namespaces and reject target clashes ([32f2f7a](https://github.com/AtomiCloud/nix-registry/commit/32f2f7ae14870762c88a92432929a0bfcf09da10))
* **obs:** scope git state to selected repositories ([ec66bda](https://github.com/AtomiCloud/nix-registry/commit/ec66bda51bd4eb85f9202225ab116767483be69d))
* **obs:** second review fixes for flat alert tier files ([44bba5d](https://github.com/AtomiCloud/nix-registry/commit/44bba5db6c5d45a0dffd04d10e14e63157eaef44))
* **obs:** support portable feature generation and repo runs ([001cfa9](https://github.com/AtomiCloud/nix-registry/commit/001cfa99ff9fbff614904d38bee90b0d5d29e903))
* **obs:** third review fixes for flat alert tier files ([243954b](https://github.com/AtomiCloud/nix-registry/commit/243954be6ce0576866306d246448e670cc40bd2d))
* **obs:** vendorHash for the third_party walker change ([0de2465](https://github.com/AtomiCloud/nix-registry/commit/0de24653e1fd793066dc9c3f30a59f6a11df9e18))

## [6.6.0](https://github.com/AtomiCloud/nix-registry/compare/v6.5.0...v6.6.0) (2026-11-20)


### ⬆️ Packages Updated ⬆️

* **obs:** add deterministic traffic shape settings ([77e435d](https://github.com/AtomiCloud/nix-registry/commit/77e435d1c15632bf4148483adf62b04ec09df404))
* **obs:** apply incidents and seed the look sandbox ([3f87272](https://github.com/AtomiCloud/nix-registry/commit/3f87272436f161efd08268d7f8c4596f0014021f))
* **obs:** bound current alert evidence by the history cutoff ([1a33e7f](https://github.com/AtomiCloud/nix-registry/commit/1a33e7fb1ffea1ce0d2de383049be21e1ec5fef8))
* **obs:** bound raw ALERTS evidence to named windows ([847859c](https://github.com/AtomiCloud/nix-registry/commit/847859c5dce95959d76aedd2e4976e605d6b6dcd))
* **obs:** clarify raw-only ALERTS timestamp provenance ([f063994](https://github.com/AtomiCloud/nix-registry/commit/f06399425d3ba078b21c6dceff08b77ec6f3eb61))
* **obs:** drop the unknown-span aside from the readme note ([fd38ff7](https://github.com/AtomiCloud/nix-registry/commit/fd38ff71876f4f523cc1fbcb621b711a847d30ea))
* **obs:** establish incident coverage from current Grafana state ([93da222](https://github.com/AtomiCloud/nix-registry/commit/93da222620e1de325a8698642154a0a5d856a29c))
* **obs:** fix alerts contracts none, look forecast and stack reuse ([56f2ec7](https://github.com/AtomiCloud/nix-registry/commit/56f2ec7869db570a734c2248ac06f40c1a22b369))
* **obs:** fix nine review findings in obs live ([d6b8ba2](https://github.com/AtomiCloud/nix-registry/commit/d6b8ba21aa5f0587ecd50225bc68ae614848b873))
* **obs:** fix round 2 of obs check and obs test ([374c6ac](https://github.com/AtomiCloud/nix-registry/commit/374c6acd076d3e34dbbb750323cfa7cf77ffd368))
* **obs:** fix the review findings of obs check and obs test ([638006b](https://github.com/AtomiCloud/nix-registry/commit/638006b77a60759e764cb907e039777296fb541e))
* **obs:** harden look replay and sandbox compatibility ([6649b66](https://github.com/AtomiCloud/nix-registry/commit/6649b66e71364725acc147b7aa39c66c6a41ebdf))
* **obs:** keep all incident paths observational and consistent ([365a34e](https://github.com/AtomiCloud/nix-registry/commit/365a34e22963c3a639f630c633d1b9af614c2eba))
* **obs:** keep observed times for zero-length live firings ([1b9a3ee](https://github.com/AtomiCloud/nix-registry/commit/1b9a3ee8bd81982fcc6df4160f81ccf25001783a))
* **obs:** keep span evidence and identity in obs live incidents ([68364d9](https://github.com/AtomiCloud/nix-registry/commit/68364d9100ad3887f43f3797d6f1aafaf7efb111))
* **obs:** live bounds store-text redaction ([fee5d84](https://github.com/AtomiCloud/nix-registry/commit/fee5d845df83389fab73a33d713913b879bfcdc6))
* **obs:** live cleans store text, typed redirect refusals ([91cb66b](https://github.com/AtomiCloud/nix-registry/commit/91cb66b8bc91da1dab0d225b174bf10b42ed3d7a))
* **obs:** live commands replay responses recorded from the sandbox ([4b3c480](https://github.com/AtomiCloud/nix-registry/commit/4b3c4801c703f30922dcbec7d517f3524682e67c))
* **obs:** live decode-error test covers all three decoders ([68314b1](https://github.com/AtomiCloud/nix-registry/commit/68314b10492f15265c21c73ff88d8647c7faf1db))
* **obs:** live hides quoted and rewritten gateway token echoes ([5047f51](https://github.com/AtomiCloud/nix-registry/commit/5047f51cbd80e4a26c7b1655543597275fc262e7))
* **obs:** live incidents rebuilds the alert state at the window start ([4e1f754](https://github.com/AtomiCloud/nix-registry/commit/4e1f754f2ac4e832c9a770657b7e1de2837100bb))
* **obs:** live never echoes a token; guard checks final URL ([7578a69](https://github.com/AtomiCloud/nix-registry/commit/7578a690088df2a9f8e93d797cb7a9fbc13b2a7e))
* **obs:** live never prints a malformed redirect Location ([9b4be76](https://github.com/AtomiCloud/nix-registry/commit/9b4be763b24424047d05e0b74a6add28308b3cd0))
* **obs:** live never prints a supplied value; redirect errors cleaned ([201949d](https://github.com/AtomiCloud/nix-registry/commit/201949d8126cff02d4f042fab1006847a422269c))
* **obs:** live prints no part of a malformed response ([7e0e3fd](https://github.com/AtomiCloud/nix-registry/commit/7e0e3fdb12421be211ea96b2d6f5a867c2a810ba))
* **obs:** live prints only its own fixed error texts ([59ea304](https://github.com/AtomiCloud/nix-registry/commit/59ea304ddb4b6f3ac73e3ded912b86be60e2b13e))
* **obs:** live reads vmauth's token list with Go quoting, first ([a29aafd](https://github.com/AtomiCloud/nix-registry/commit/a29aafdc433ebf7d64ee0c271ae4fe3123fb0021))
* **obs:** live shape columns are seed.ShapeSettings ([f5e3fef](https://github.com/AtomiCloud/nix-registry/commit/f5e3fef1a96d469a7729c27d18f0ac4869ba7b22))
* **obs:** live shape phase and gaps use the whole requested window ([78eb11f](https://github.com/AtomiCloud/nix-registry/commit/78eb11f60ef0ab3353137447760821bc86f89160))
* **obs:** live store text hides merged spans and vmauth token lists ([d1173b7](https://github.com/AtomiCloud/nix-registry/commit/d1173b7689cecb9ebf027708832a8770b2802239))
* **obs:** live usage exit rules, streams per landscape, Tempo null ([4b64513](https://github.com/AtomiCloud/nix-registry/commit/4b645138ed01e12796dbb9e22febb88f36cc3f81))
* **obs:** live usage reuses assert, per landscape, both thresholds ([ecc15bb](https://github.com/AtomiCloud/nix-registry/commit/ecc15bbc0d34a14b0f6cf977d850694b52dd5ef0))
* **obs:** look prompt calls the Firing time an estimate ([657ee85](https://github.com/AtomiCloud/nix-registry/commit/657ee856dc1715d6fb691a95dec4a97b2e19a288))
* **obs:** look prompt does not claim auto-refresh is off ([238a29f](https://github.com/AtomiCloud/nix-registry/commit/238a29fd24e29ab1605dde2c0d3573494bdb5c38))
* **obs:** look prompt says to reload for Firing ([a824539](https://github.com/AtomiCloud/nix-registry/commit/a8245392ee14f80739a8b49cf018b4a0e5afb123))
* **obs:** look seed mark, forecast reuse and window expiry fixes ([c538eda](https://github.com/AtomiCloud/nix-registry/commit/c538eda1c9911ef9cc98ce36602bf74db4b6d78a))
* **obs:** make legacy shape goldens portable ([9bf6da8](https://github.com/AtomiCloud/nix-registry/commit/9bf6da87e2da4166cbb9e4285ed42e4d0719bba8))
* **obs:** measure only observed spans in live incidents ([53d4571](https://github.com/AtomiCloud/nix-registry/commit/53d45711f67b190683d5e33c918c185935c2f900))
* **obs:** merge current regroup integration branch ([e3f799c](https://github.com/AtomiCloud/nix-registry/commit/e3f799cff78db5bc47a62eef70bb0bf27540d078))
* **obs:** migration notes keep the [empty] exception ([1c3f811](https://github.com/AtomiCloud/nix-registry/commit/1c3f81157a291933520320414545da0b96555a3a))
* **obs:** migration notes match the code sentence by sentence ([a092628](https://github.com/AtomiCloud/nix-registry/commit/a092628791268ca47abb0cb3608618767804d75a))
* **obs:** migration notes name the 0.4 output changes ([f8198a1](https://github.com/AtomiCloud/nix-registry/commit/f8198a1033fbc029b9f736e0b472f298175c81b0))
* **obs:** migration notes qualify look --keep and Firing timing ([595e5f2](https://github.com/AtomiCloud/nix-registry/commit/595e5f22046f961384cc6a7f2522da0ea7c52396))
* **obs:** migration notes qualify when look's alerts fire ([1ec63bd](https://github.com/AtomiCloud/nix-registry/commit/1ec63bd99c5883bc1e2a406b4793e5f1f91ee2db))
* **obs:** new vendorHash for the promql parser test dependency ([5ae3b7a](https://github.com/AtomiCloud/nix-registry/commit/5ae3b7a88547fa55702a68a4a90b9401fc72c15a))
* **obs:** obs check --contracts none runs the query rules too ([d08ae85](https://github.com/AtomiCloud/nix-registry/commit/d08ae85da4cc852aceb1441bcc1ab2a11aaa2c16))
* **obs:** obs check runs the query checks, new obs test ([fb0e151](https://github.com/AtomiCloud/nix-registry/commit/fb0e1516e2bf47ee064728b8f6e1fd678e4cf5ff))
* **obs:** obs live usage, shape, incidents, look ([a87af00](https://github.com/AtomiCloud/nix-registry/commit/a87af0082a22bb8fb3c9a3189b970c60907ba04d))
* **obs:** one sandbox setup or removal per project at a time ([7d618b1](https://github.com/AtomiCloud/nix-registry/commit/7d618b1388cad508fb526b0c16c346f16bd19c08))
* **obs:** preserve sandbox provisioning and pin review assertions ([1839b96](https://github.com/AtomiCloud/nix-registry/commit/1839b962a7aacf10083e7c7772b05e36eb41e154))
* **obs:** preserve title ambiguity across rule renames ([1992775](https://github.com/AtomiCloud/nix-registry/commit/1992775ca2cafec403da17ec3a58a60117e6ff18))
* **obs:** prove direct-evidence and ambiguous-identity guards ([266a63a](https://github.com/AtomiCloud/nix-registry/commit/266a63a1e9b4d0e02cb3ec729a1933b81bd388c8))
* **obs:** qualify the zero-length firing note in the readme ([00b0ff5](https://github.com/AtomiCloud/nix-registry/commit/00b0ff5a166b60b14379333ea82f8b8cba54efc2))
* **obs:** read-only guarantee names direct paths and redirects ([7a2a9e0](https://github.com/AtomiCloud/nix-registry/commit/7a2a9e0dbdf343708aa6161e163a4640fb1b9d6b))
* **obs:** README lists the real look run and what is not tested ([93d04de](https://github.com/AtomiCloud/nix-registry/commit/93d04de41213533c38e70085ea0be89a5d4071fe))
* **obs:** reconstruct live alert instances and preserve diagnostics ([d31cdc5](https://github.com/AtomiCloud/nix-registry/commit/d31cdc502a40949d706df9eb99eac879f4b69f3b))
* **obs:** release obs 0.5.0 ([9667758](https://github.com/AtomiCloud/nix-registry/commit/9667758e1b62a7f801b42966d85707a869ebbb70))
* **obs:** replay loads the project with the strict rule ([d0fef81](https://github.com/AtomiCloud/nix-registry/commit/d0fef817a53e7eeb883fcb603486c4157d24b120))
* **obs:** report Grafana firing evidence without claiming misses ([e4e59e9](https://github.com/AtomiCloud/nix-registry/commit/e4e59e9fbe9b83782263f854278ef35bede96365))
* **obs:** retain partial firing when later samples exceed cap ([22f06e5](https://github.com/AtomiCloud/nix-registry/commit/22f06e5175eaaa45c908a5662afecebfe013b402))
* **obs:** say when live incidents report an earlier start ([13ce246](https://github.com/AtomiCloud/nix-registry/commit/13ce246256b3e80624c7c30d410e633a7521a392))
* **obs:** scope capped-window status to completed windows ([287adfc](https://github.com/AtomiCloud/nix-registry/commit/287adfcda6c1afd6171a14efd2701b1a55e6405d))
* **obs:** scope the zero-length firing note to known spans ([d4187e6](https://github.com/AtomiCloud/nix-registry/commit/d4187e6ad06d5947109a695fd70933aecdf4e183))
* **obs:** skip a title match another fired alert shares ([90cbafb](https://github.com/AtomiCloud/nix-registry/commit/90cbafb40ee7ca513a0675c2a43c4c06fd905cf6))
* **obs:** start unseen live spans at the entry, count all titles ([0f55bf5](https://github.com/AtomiCloud/nix-registry/commit/0f55bf579cbcff3007bf98a63fe79d839d9f357f))
* **obs:** test every bad sandbox project name hits the name check ([8cc77de](https://github.com/AtomiCloud/nix-registry/commit/8cc77de851c7d47973095abae7efc6008f7e833c))
* **obs:** test vmauth token list with an escaped quote ([070117f](https://github.com/AtomiCloud/nix-registry/commit/070117fd4ad42f9fa0232f3e942db87f80c4a51b))
* **obs:** the sandbox lock is a plain file in /tmp, never a symlink ([a1acb7c](https://github.com/AtomiCloud/nix-registry/commit/a1acb7cc12dddf200f69915ddc3669e77cfc50c7))
* **obs:** the sandbox lock is shared per project and fails closed ([222cede](https://github.com/AtomiCloud/nix-registry/commit/222cedecc6239d81887288b5d1588393169e9c60))
* **obs:** the sandbox lock opens without blocking ([9157c26](https://github.com/AtomiCloud/nix-registry/commit/9157c26addbf55995a68fc6c67c226d111db4ee9))
* **obs:** use raw ALERTS timestamps and prove exact observation times ([d1a0fa8](https://github.com/AtomiCloud/nix-registry/commit/d1a0fa85859e4df6dd0e89e094142f2c116e1a77))
* **obs:** verify look provisions concrete profile datasource ([8a8df4a](https://github.com/AtomiCloud/nix-registry/commit/8a8df4a2ff9a173e9b7758be9cb60e01a1b2b9eb))

## [6.5.0](https://github.com/AtomiCloud/nix-registry/compare/v6.4.0...v6.5.0) (2026-11-18)


### ⬆️ Packages Updated ⬆️

* **obs:** contract round 2: VM stored names, clash table ([10ca453](https://github.com/AtomiCloud/nix-registry/commit/10ca453365a999a6a046c206ba615d2b4436593b))
* **obs:** contract round 3 fixes ([1e6e94d](https://github.com/AtomiCloud/nix-registry/commit/1e6e94d9f6a0e7b569e31a3adc26bb075b626fd4))
* **obs:** migration note names obs alerts as reading every contract ([9d05be1](https://github.com/AtomiCloud/nix-registry/commit/9d05be12d09a39cd22f311c544097e461a671ec5))
* **obs:** obs 0.4.0, migration notes for the contract step ([6ec8fa9](https://github.com/AtomiCloud/nix-registry/commit/6ec8fa9e112e454113d4847043447f0e058e9957))
* **obs:** regex name selectors see expanded platform names ([37495c0](https://github.com/AtomiCloud/nix-registry/commit/37495c07dc97e87b7e4e30b676ab53382e1b763c))
* **obs:** settle the CodeRabbit findings on the contract step ([dc2fbea](https://github.com/AtomiCloud/nix-registry/commit/dc2fbea9b3e58818f3195c5c1b74efdcec49d3a5))
* **obs:** source: entries, estimate labels, keep-list ([65fc914](https://github.com/AtomiCloud/nix-registry/commit/65fc91481032a5125786a6c5013f90bc7dbeef65))
* **obs:** vendorHash for the VictoriaMetrics OTLP parity test ([8c5328a](https://github.com/AtomiCloud/nix-registry/commit/8c5328a014519aef3241855f10a3c5c0e92addc3))

## [6.4.0](https://github.com/AtomiCloud/nix-registry/compare/v6.3.0...v6.4.0) (2026-11-18)


### ⬆️ Packages Updated ⬆️

* **obs:** aggregations reset the live label scope ([b364e90](https://github.com/AtomiCloud/nix-registry/commit/b364e902b89ff67b55f20bb808738785073b8c3a))
* **obs:** binary ops keep one side's query-made labels ([8f79a84](https://github.com/AtomiCloud/nix-registry/commit/8f79a84363b2974762ac6bc0afda68b942273c44))
* **obs:** copy Primordial's vminsert relabel config exactly ([cc531e0](https://github.com/AtomiCloud/nix-registry/commit/cc531e0891e1975a5c85e0be8ff2bcc8b4645100))
* **obs:** correct the README's live label and Tempo cutoff wording ([323ad3b](https://github.com/AtomiCloud/nix-registry/commit/323ad3b9c52a4d6fdf00a4d48eb289a682ea3ca8))
* **obs:** follow the engine's result-label rules in live ([de0a0ec](https://github.com/AtomiCloud/nix-registry/commit/de0a0ec8635a0bf4f40a8dcc5207713acffb7d97))
* **obs:** judge label spelling in pod keys, variables, runs ([d0d14e0](https://github.com/AtomiCloud/nix-registry/commit/d0d14e06777370a05a66467ef4c99c07e77136b3))
* **obs:** keep dots in VictoriaMetrics label names ([4783f33](https://github.com/AtomiCloud/nix-registry/commit/4783f337286a1e9bc18727f10a42dc67b9dd1a4f))
* **obs:** mirror the labelmap in the sandbox, exact TraceQL names ([41736c5](https://github.com/AtomiCloud/nix-registry/commit/41736c50a375c89b1cab848648dae3aff8befb9a))
* **obs:** no real landscape names in the new fixtures and README ([79ee4e9](https://github.com/AtomiCloud/nix-registry/commit/79ee4e96066bba971a201a7afd934b580be64f93))
* **obs:** obs 0.3.0, note trace panels run under Tempo limits ([679c829](https://github.com/AtomiCloud/nix-registry/commit/679c829cacda42258eb54a877b78eca7c9d92b2e))
* **obs:** obs.yaml round 2, limits and image checks ([d456604](https://github.com/AtomiCloud/nix-registry/commit/d456604b70f1d217b54743399f22fc3ee942676b))
* **obs:** obs.yaml versions and thresholds, evaluator check ([3480d71](https://github.com/AtomiCloud/nix-registry/commit/3480d71917efdbd8a906546bbd1c48ddc4dc041d))
* **obs:** query-made labels and label_values parsing ([30592d3](https://github.com/AtomiCloud/nix-registry/commit/30592d34a892f82dead18798e73afe954fe19031))
* **obs:** report a wrong label spelling once in live ([d5d06aa](https://github.com/AtomiCloud/nix-registry/commit/d5d06aa33f0846ac03ea7627410847abca52a23b))
* **obs:** scalar sides and group_left/right follow the engine ([ce7b043](https://github.com/AtomiCloud/nix-registry/commit/ce7b0431ac1ed560f6afa23318fb7d54629b11ab))

## [6.3.0](https://github.com/AtomiCloud/nix-registry/compare/v6.2.0...v6.3.0) (2026-11-18)


### 🐛 Bug Fixes 🐛

* **obs:** keep release gate fixtures independent of identity ([5024ffa](https://github.com/AtomiCloud/nix-registry/commit/5024ffafc4b58f95a168fb34f572272149a34153))
* **obs:** parity comparator rejects non-finite mismatches ([92d7ac3](https://github.com/AtomiCloud/nix-registry/commit/92d7ac3d20ac48b21fb89d30ef9df57f6f44ffb5))
* **obs:** preserve TraceQL values and query models ([e462cb4](https://github.com/AtomiCloud/nix-registry/commit/e462cb4af6269da41d2000b0c8931aa32f229c5a))
* **obs:** remove parity anonymous volumes during cleanup ([24867be](https://github.com/AtomiCloud/nix-registry/commit/24867be183e9940a19609f238f6d27fc4b388c07))
* **obs:** sandbox test stubs use /bin/sh ([e5246de](https://github.com/AtomiCloud/nix-registry/commit/e5246de2d09f1fc42a703fdc1f67ba94e1572ce8))


### ⬆️ Packages Updated ⬆️

* **obs:** a bare dollar is not a dashboard variable ([4e5c736](https://github.com/AtomiCloud/nix-registry/commit/4e5c73618def87fb0b3a8a17d4434a1044d30024))
* **obs:** a competing registration poisons the signal port ([01689d1](https://github.com/AtomiCloud/nix-registry/commit/01689d1d6a51dc22e07d8d4c0c5d2ac123290136))
* **obs:** activate trace parity after dependencies land ([387e7de](https://github.com/AtomiCloud/nix-registry/commit/387e7de236b1aa09ed6130dbcdaffb245d4a72b9))
* **obs:** address store, symbol and sizing review ([0e6ca43](https://github.com/AtomiCloud/nix-registry/commit/0e6ca43b4de0eb477975cf0dad94bceae56d9dd9))
* **obs:** alerts in the embedded engines ([e9d06dd](https://github.com/AtomiCloud/nix-registry/commit/e9d06dd20efc8492ecf132f32e0ccd889d63770a))
* **obs:** align panel query times with Grafana ([8d8f1e6](https://github.com/AtomiCloud/nix-registry/commit/8d8f1e66ba67d0a01415d64cb420e8686f15816e))
* **obs:** allow-list store move routing and single restore ([ff6545f](https://github.com/AtomiCloud/nix-registry/commit/ff6545fea4729f31363fc2296996972f88e2de8d))
* **obs:** apply chart query limits and gate releases ([95c4444](https://github.com/AtomiCloud/nix-registry/commit/95c4444f6fe5a7a37a651f20bf7a7f5f989f1771))
* **obs:** assert pruning checks capture query inputs ([1442851](https://github.com/AtomiCloud/nix-registry/commit/144285155f0d14b30a3fb1ae868a519b140a05a0))
* **obs:** bun generator for obs gen (signals.ts, golden, tsc check) ([231088d](https://github.com/AtomiCloud/nix-registry/commit/231088d549801376554ff51503cc604fbd06419c))
* **obs:** bun golden tree, check and gen e2e tests, README ([0ad0b26](https://github.com/AtomiCloud/nix-registry/commit/0ad0b26441c1f9238a0ec21eed869ff963ca14d7))
* **obs:** Bun guard reads a frozen deep copy of its tables ([fc51359](https://github.com/AtomiCloud/nix-registry/commit/fc51359f001d6baa59070e94f8e6a24d898ac6bc))
* **obs:** Bun registers its tables once and poisons on a foreign one ([5e01365](https://github.com/AtomiCloud/nix-registry/commit/5e01365d99dbbd1dd254245dd7f084c492ff2b4f))
* **obs:** centralize pins and compare real store results ([1c41555](https://github.com/AtomiCloud/nix-registry/commit/1c41555942a0f8f325e04d0735735ff620c6a4cc))
* **obs:** chart check nested image of an own path is own ([2f51e4a](https://github.com/AtomiCloud/nix-registry/commit/2f51e4a4c4b1e67770ff990af3a6497523dc030e))
* **obs:** chart check proof per alias and per image ([bc12041](https://github.com/AtomiCloud/nix-registry/commit/bc120411395aa84ac2418108830b0df2d4b19cb6))
* **obs:** chart check tempo wrapper with nested image ([aff234e](https://github.com/AtomiCloud/nix-registry/commit/aff234ec3585e99288ecae4c6c88879517a8c022))
* **obs:** check hot rows apart from identity context ([9621bd7](https://github.com/AtomiCloud/nix-registry/commit/9621bd7f0953aaf4587ede718436a703794e654f))
* **obs:** check store move manifests against live objects ([4175832](https://github.com/AtomiCloud/nix-registry/commit/4175832a13b9098d3673eed34568073c059e34cd))
* **obs:** close signal forging with a run-time guard per language ([6da9a8e](https://github.com/AtomiCloud/nix-registry/commit/6da9a8ed5259fa89392a02faa243aaa99d867582))
* **obs:** close store move round-6 review findings ([5a8f3b0](https://github.com/AtomiCloud/nix-registry/commit/5a8f3b02ac43a0e3cd4169e619ab152a00be22e9))
* **obs:** compare duplicate functions in source order ([f4b5d72](https://github.com/AtomiCloud/nix-registry/commit/f4b5d7245bfb9abd4917b3d6905d7d5dbb8aeaff))
* **obs:** compare Grafana panels and preserve parity evidence ([ef34604](https://github.com/AtomiCloud/nix-registry/commit/ef3460484cee4703ed86ecf57f32a78ca120c158))
* **obs:** compare raw alert counts and isolate profiles ([4d07431](https://github.com/AtomiCloud/nix-registry/commit/4d074317a20950b9cc790b09aac02b2d02eaf9bd))
* **obs:** contract schema, generator interface and fixture contract ([e7fb941](https://github.com/AtomiCloud/nix-registry/commit/e7fb9415f9261eb948c696b66a1b69bc1fb4965b))
* **obs:** copy writable interface stubs for checks ([68278f1](https://github.com/AtomiCloud/nix-registry/commit/68278f17bb3c2294f8c8dfc156dcbd28c7d31284))
* **obs:** count significant duplicate declarations on both sides ([be61aad](https://github.com/AtomiCloud/nix-registry/commit/be61aadfe037b212fb37336b93536c389c993562))
* **obs:** digest-pinned images, engine tag shapes, usage ([ec9b0d1](https://github.com/AtomiCloud/nix-registry/commit/ec9b0d1dfdf24cc304e251a19f4cbdd945804c6a))
* **obs:** dotnet and dart generators for obs gen ([28539dc](https://github.com/AtomiCloud/nix-registry/commit/28539dcba26f1d315ed28e7d66143a154c69e94e))
* **obs:** dotnet and dart targets back in the fixture contract ([7a9b36d](https://github.com/AtomiCloud/nix-registry/commit/7a9b36da29f1f48a53a2f14adaff583a82d5dd03))
* **obs:** drop duplicate contract span-name wiring ([4daff7e](https://github.com/AtomiCloud/nix-registry/commit/4daff7e2dbbd812ba0be53c2574d49f7d44e46a3))
* **obs:** exclude fixture generator from the binary package ([ffe0f27](https://github.com/AtomiCloud/nix-registry/commit/ffe0f27bb55788e3ab39a755f1ce774b87fddb29))
* **obs:** final integration pass ([63a3673](https://github.com/AtomiCloud/nix-registry/commit/63a3673c0017159998486da57ef0191f20a5010a))
* **obs:** fix PR 111 review 3: flush, units, event forms, trace scope ([6a28b50](https://github.com/AtomiCloud/nix-registry/commit/6a28b50c1cd3adaca9e95a2c796084ca4345789d))
* **obs:** fix PR 111 review: stream fields, zero values, name checks ([a891179](https://github.com/AtomiCloud/nix-registry/commit/a8911793eac4dcfd57506cadf022671d2e86d82b))
* **obs:** fix PR 111 round 2 findings and add generator fuzz ([c049787](https://github.com/AtomiCloud/nix-registry/commit/c0497879bb47dd95fd385c7cf28f47c636eb69df))
* **obs:** fix sandbox volumes, settings and look ([0fd28be](https://github.com/AtomiCloud/nix-registry/commit/0fd28beb9a9d182015be66cfc93e5800ab24a16b))
* **obs:** fix store move DaemonSet, routing and rollback ([075c421](https://github.com/AtomiCloud/nix-registry/commit/075c421ac866bce6edef8e4450eecebe828f6403))
* **obs:** fix TraceQL dispatch and link regressions ([bdc2cc0](https://github.com/AtomiCloud/nix-registry/commit/bdc2cc02825e241af35a68345c89e2210d137ad8))
* **obs:** fixture targets go and bun, bun output prettier-stable ([f84d972](https://github.com/AtomiCloud/nix-registry/commit/f84d972ce3f48f219e7da264ccc36dde1252e7fa))
* **obs:** format pinned referee setup ([87c1143](https://github.com/AtomiCloud/nix-registry/commit/87c1143da398fed08d477c5cb1eb2b3f81dfbdcd))
* **obs:** go generator, gen driver and golden fixture ([7d5ada3](https://github.com/AtomiCloud/nix-registry/commit/7d5ada392b8bb7a3dcc94bb6b42d62f0e6019286))
* **obs:** guard checks label types, values and one-shot tables ([b1b952f](https://github.com/AtomiCloud/nix-registry/commit/b1b952f030accb5534d40b110a1b1b3a746060e3))
* **obs:** guard exact pairing against shifted duplicate groups ([adabd1a](https://github.com/AtomiCloud/nix-registry/commit/adabd1af90fc676aa3ec4dcf26c8121ccc94c74a))
* **obs:** harden profile identity and series assertions ([83286d9](https://github.com/AtomiCloud/nix-registry/commit/83286d9a2bd8c2ab9774fc9914c3f1119e812f2d))
* **obs:** integrate alert parity and limit refusals ([26cf35f](https://github.com/AtomiCloud/nix-registry/commit/26cf35f9dcc35a320440379c64e1b87b31135d45))
* **obs:** integrate TraceQL parity with base ([0ac372e](https://github.com/AtomiCloud/nix-registry/commit/0ac372e7e8d313907ed7c9ef8a89e2b0dd898925))
* **obs:** keep parity current with sandbox base ([16b4ebb](https://github.com/AtomiCloud/nix-registry/commit/16b4ebb52a1f0a8ee96068119d0a35f13b0a1cd9))
* **obs:** keep symbolizer an optional runtime tool ([6f7b11f](https://github.com/AtomiCloud/nix-registry/commit/6f7b11f207d7639f2a1e7aed143f78a83269312e))
* **obs:** live drops assumed filters and names recording-rule reads ([74bfeeb](https://github.com/AtomiCloud/nix-registry/commit/74bfeeb11fe8b39d82a52759b42dd25796f788d8))
* **obs:** load only read log events, stop pinning VL buffers ([485f932](https://github.com/AtomiCloud/nix-registry/commit/485f9321900c15ac0d8332e831a144cf172c43ae))
* **obs:** merge obs-full into final pass ([a8b55b8](https://github.com/AtomiCloud/nix-registry/commit/a8b55b8825151848b3f8aa49995b87d25525a711))
* **obs:** merge obs-full into parity ([a607a5b](https://github.com/AtomiCloud/nix-registry/commit/a607a5b457e93a3bd16208d897978aff932b3367))
* **obs:** obs alerts evaluates TraceQL rules ([98bbd9a](https://github.com/AtomiCloud/nix-registry/commit/98bbd9addf970e57ecf0de077e5000d02cf1eda7))
* **obs:** obs alerts GC settings for per-query engine buffers ([dd04737](https://github.com/AtomiCloud/nix-registry/commit/dd04737361c17d18c5dac1ef8609fdb028bf8b8f))
* **obs:** obs check, obs gen and contract name checks ([b3acd17](https://github.com/AtomiCloud/nix-registry/commit/b3acd179bfe238b68ef18bfc77e1291ec6689fd2))
* **obs:** OBS_VERIFY_PRUNE self-check for obs alerts ([a3c86b4](https://github.com/AtomiCloud/nix-registry/commit/a3c86b4e47c66b40a9fe7edee8170f83cbdd0c28))
* **obs:** own engine image proves a dependency ([d21ff90](https://github.com/AtomiCloud/nix-registry/commit/d21ff903a1a52697c72866e2e1dc45f1afa5d891))
* **obs:** pin declaration identity in median regression tests ([3988138](https://github.com/AtomiCloud/nix-registry/commit/398813872d759b687ff81a843c4a0ba1324cdadc))
* **obs:** pin referee digests and add feature parity adapters ([e006a1c](https://github.com/AtomiCloud/nix-registry/commit/e006a1cdc7d256daccd9a9a95288465544e8f4f9))
* **obs:** preserve function identity and check every series ([f8ce77f](https://github.com/AtomiCloud/nix-registry/commit/f8ce77f238f980704d13ba29c9c61c3a15955369))
* **obs:** preserve LogsQL stats identities and run isolation ([aa2085a](https://github.com/AtomiCloud/nix-registry/commit/aa2085af95fbe76612a9751bcc46f04d15f74a94))
* **obs:** preserve version output for vendored engine pins ([f730156](https://github.com/AtomiCloud/nix-registry/commit/f7301566b364665695a0abeb2ae21253f1c78290))
* **obs:** profile summarize, baseline and compare ([ba313d0](https://github.com/AtomiCloud/nix-registry/commit/ba313d0826de905d1259e9025649701c1394d4fd))
* **obs:** project trace sources with lazy metric loading ([56e3e4a](https://github.com/AtomiCloud/nix-registry/commit/56e3e4a5776173bba93bdb72563f6536a99672f5))
* **obs:** prune log events only from a sound superset ([6dc3120](https://github.com/AtomiCloud/nix-registry/commit/6dc3120b7f938bcc53408b7eed8ec45386fd8dee))
* **obs:** README section for the VictoriaLogs speed table ([bc7bde7](https://github.com/AtomiCloud/nix-registry/commit/bc7bde724bd74fe8a3fa99dbd9b7cb0d5640e815))
* **obs:** refuse missing fixture and alert minute coverage ([5044bd5](https://github.com/AtomiCloud/nix-registry/commit/5044bd5c99a6a8e23bbf763e24ac5463ad7dcefc))
* **obs:** refuse readiness and service mutation bypasses ([990c94e](https://github.com/AtomiCloud/nix-registry/commit/990c94ebc3c4813f1e357ba42304e4d4457c93e1))
* **obs:** release fixes from the final review ([fb59a93](https://github.com/AtomiCloud/nix-registry/commit/fb59a934dbde61e1959747a190794d422ccbbeeb))
* **obs:** require complete pruning verification snapshots ([fc500a0](https://github.com/AtomiCloud/nix-registry/commit/fc500a0058e0b73034866655625d5561a3a86107))
* **obs:** require live query snapshots in pruning checks ([0c523ec](https://github.com/AtomiCloud/nix-registry/commit/0c523ec41aaabd5cf5424fe097662213eed417cd))
* **obs:** reserve exact declarations before source ordering ([2a158fb](https://github.com/AtomiCloud/nix-registry/commit/2a158fb2a79eb8147d325e16affc1e6631cef181))
* **obs:** resolve alert parity review findings ([d7b6d97](https://github.com/AtomiCloud/nix-registry/commit/d7b6d97abb1b314fcce0ef8bbaa29b6c36219096))
* **obs:** restore the profile noise formula, guard rm paths in run.sh ([ec87b28](https://github.com/AtomiCloud/nix-registry/commit/ec87b28169d5c3034eba3e1073c5f8bdae71c292))
* **obs:** retain profile and image build evidence ([46c5d91](https://github.com/AtomiCloud/nix-registry/commit/46c5d9104cd80d677222d222e7147195990a69bb))
* **obs:** sandbox, scrape and look ([9457545](https://github.com/AtomiCloud/nix-registry/commit/9457545484228259ee2e81804c0d0a5939957b0e))
* **obs:** selector terms need the label key, even for empty values ([ed1e20f](https://github.com/AtomiCloud/nix-registry/commit/ed1e20f952207fe415b558fc5e0055d9b7642172))
* **obs:** series assert against the contract ([0257d0b](https://github.com/AtomiCloud/nix-registry/commit/0257d0b2368f4b4dbbdb9639afc53104e9e0d3bb))
* **obs:** share interface types in generated signals ([cb2940c](https://github.com/AtomiCloud/nix-registry/commit/cb2940cc9b178e6ad40d3dd438746c5cbb74a2b5))
* **obs:** speed fixtures carry the contract and measured expectations ([e9c5560](https://github.com/AtomiCloud/nix-registry/commit/e9c55605e41bb233ed062c37c80432ef072d795a))
* **obs:** speed fixtures name alerts by uid, scale count thresholds ([8715a88](https://github.com/AtomiCloud/nix-registry/commit/8715a88125a9d6c7e2a66135915515cbfbc0a659))
* **obs:** speed table after the alerts profiling fixes ([e2713cb](https://github.com/AtomiCloud/nix-registry/commit/e2713cb49395c7e586ac93eba3062fb2052c55ff))
* **obs:** speed-table fixture generator and benchmark runner ([3a63c4e](https://github.com/AtomiCloud/nix-registry/commit/3a63c4e2b2d7fc2c9b7e59998bc59a779242abc1))
* **obs:** split event form fixture into phrase and prefix rules ([14c495b](https://github.com/AtomiCloud/nix-registry/commit/14c495bb1b4a5d7137a85fe159088305d0c384da))
* **obs:** store move builds every change to existing objects ([be665f6](https://github.com/AtomiCloud/nix-registry/commit/be665f6539e360769db2350198d7e355a2036c33))
* **obs:** store move, stack decoder and sizing ([c245302](https://github.com/AtomiCloud/nix-registry/commit/c24530287815cf17b656f6d449c09b5d8a4459e0))
* **obs:** tempo chart image path in chart check ([13bc95a](https://github.com/AtomiCloud/nix-registry/commit/13bc95a4d5b2a94bc964a4402913c84d5a5e4b1c))
* **obs:** test escaped sibling matchers ([058a799](https://github.com/AtomiCloud/nix-registry/commit/058a799d53823f6d977264e3294e4c32bd7c2377))
* **obs:** trace alerts follow Tempo's end cutoff and alignment ([1fa04f3](https://github.com/AtomiCloud/nix-registry/commit/1fa04f3615788ea6576121de6955035a26f20ea4))
* **obs:** TraceQL checks and obs links ([477c452](https://github.com/AtomiCloud/nix-registry/commit/477c452d9e1332375e056731877aaea7bb0dc2ce))
* **obs:** TraceQL projection drift, trace ID variable ([d4eecbd](https://github.com/AtomiCloud/nix-registry/commit/d4eecbd3e7df1667b14f8847eb990447d8e15718))
* **obs:** typecheck expects CS1729 for a made-outside C# value ([95c55ae](https://github.com/AtomiCloud/nix-registry/commit/95c55aeff202fc872375e1c2381607b77532f0ce))
* **obs:** validate nested log queries and snapshot pruning inputs ([7f938fc](https://github.com/AtomiCloud/nix-registry/commit/7f938fc1e23e5b07edd7e6ca8a13db4f7b002d24))
* **obs:** vendorHash for the added field filter forms ([1d38276](https://github.com/AtomiCloud/nix-registry/commit/1d38276c59f045d8aa320cc717cb67ccffc15ab0))
* **obs:** vendorHash for the added field-filter walker ([39e3de3](https://github.com/AtomiCloud/nix-registry/commit/39e3de34140e49f28914d80a6be27679261b5e34))
* **obs:** vendorHash for the marked VictoriaLogs file change ([b17221d](https://github.com/AtomiCloud/nix-registry/commit/b17221d4f4ad99cd99f0ae95451992b7b7b026d3))
* **obs:** vendorHash for the pprof reader ([69d1e2e](https://github.com/AtomiCloud/nix-registry/commit/69d1e2e9c78a04204d23322c77150c1736a94f09))
* **obs:** vendorHash with the contract and pprof modules ([9ac06d2](https://github.com/AtomiCloud/nix-registry/commit/9ac06d212bc84a44ca48aefa43373acb0cbefb18))
* **obs:** verify alert evaluation and event filters ([6080899](https://github.com/AtomiCloud/nix-registry/commit/60808993ff977f29d290b8220b8c993ad29b63b9))
* **obs:** verify recursive log policy and pruning ([25ded56](https://github.com/AtomiCloud/nix-registry/commit/25ded560162e2c36076539db01f5e5eb508f0a62))
* **obs:** verify temporal query request bounds ([3d80e3f](https://github.com/AtomiCloud/nix-registry/commit/3d80e3fc2ae502d7d561665766d3b454506dd556))
* **obs:** verify TraceQL metrics and record real parity results ([26354a2](https://github.com/AtomiCloud/nix-registry/commit/26354a22406e66b27973db8b9c2af83fe2fd1781))
* **obs:** walk orphans from the git root, refuse escaping out paths ([3b35d68](https://github.com/AtomiCloud/nix-registry/commit/3b35d68fed61e85862ece70faaa3ace6f64f3cc1))


### Documentation Updates

* ul run.sh checks --from ranking inside the pastry folder ([72796a3](https://github.com/AtomiCloud/nix-registry/commit/72796a356f4f72a5155088fbcd667cf2af64e0e3))
* use a made-up cooking example in the ul test fixture ([b954485](https://github.com/AtomiCloud/nix-registry/commit/b954485c889f513873c5f94a466446eb67a33870))

## [6.2.0](https://github.com/AtomiCloud/nix-registry/compare/v6.1.0...v6.2.0) (2026-11-18)


### 🐛 Bug Fixes 🐛

* **ul:** remove the session layer ([bcf0b9e](https://github.com/AtomiCloud/nix-registry/commit/bcf0b9e2f808bd16462e0f558bdb9550779512e7))
* **ul:** run git in the C locale, resolve relative --from on real path ([8fa6e41](https://github.com/AtomiCloud/nix-registry/commit/8fa6e41ddc31ebc0308a114c1e68a96b215f7d4d))
* **ul:** settle the ten CodeRabbit findings on the ul PR ([22022f1](https://github.com/AtomiCloud/nix-registry/commit/22022f12f4789bf916f5b807b78ad7cb89951374))
* **ul:** stop on a refusing git, resolve symlinks, report bad reads ([3867f0d](https://github.com/AtomiCloud/nix-registry/commit/3867f0dbf9b92cf2221c3cae95619e7821e39827))
* **ul:** test --root through a symlinked cwd, skip untranslated git ([8581a64](https://github.com/AtomiCloud/nix-registry/commit/8581a6405bb22cfbed810bad51400b320e9e5f31))


### ✨ New Packages ✨

* **ul:** add the ubiquitous-language tool ([baee23c](https://github.com/AtomiCloud/nix-registry/commit/baee23c9b0fd7b5168840233e8c90538487813dc))

## [6.1.0](https://github.com/AtomiCloud/nix-registry/compare/v6.0.0...v6.1.0) (2026-11-16)


### 🐛 Bug Fixes 🐛

* **obs:** fill $__auto_interval_<var>, name an unset datasource variable ([9f0a227](https://github.com/AtomiCloud/nix-registry/commit/9f0a227ba340d499bd773c1a36c6567c74bf3d49))
* **obs:** report a panel query that does not parse once ([24c82cd](https://github.com/AtomiCloud/nix-registry/commit/24c82cda777604fd9229b500d1cf692aea9702ac))


### ✨ New Packages ✨

* **obs:** add the observability query check ([eda3d81](https://github.com/AtomiCloud/nix-registry/commit/eda3d812944ff055809a60cd4258a69558a67926))


### ⬆️ Packages Updated ⬆️

* **obs:** add the local parity run against real stores ([bb3f03e](https://github.com/AtomiCloud/nix-registry/commit/bb3f03ecb9b17d7371e63634e9db09763915d105))

## [6.0.0](https://github.com/AtomiCloud/nix-registry/compare/v5.15.0...v6.0.0) (2026-11-16)


### ⚠ BREAKING CHANGES

* `chart-checks labels` is gone, and a chart-checks.yaml
that sets `chart.labels` or `chart.labelPrefix` is now refused as an
unknown key (exit 3).

### ✨ New Packages ✨

* kubectl-validate from a pinned main commit (Kubernetes 1.35) ([8443b6d](https://github.com/AtomiCloud/nix-registry/commit/8443b6d62d455282f800020d598d6ded2238184d))


### ⬆️ Packages Updated ⬆️

* chart-checks check-chart reports every failure ([ab45427](https://github.com/AtomiCloud/nix-registry/commit/ab454275f6c1acf0de959c098d3b076b3b542316))
* infralint and infralint-helm carry chart-checks ([7d9b995](https://github.com/AtomiCloud/nix-registry/commit/7d9b9958569f2d6f3881f3e86487892ac4dd3b1a))


### ❌ Removed Packages ❌

* chart-checks drops its own every-kind labels step ([c1b90f3](https://github.com/AtomiCloud/nix-registry/commit/c1b90f304b07dc9972f1087394ddba3cb4b1cca9))

## [5.15.0](https://github.com/AtomiCloud/nix-registry/compare/v5.14.0...v5.15.0) (2026-11-15)


### 🐛 Bug Fixes 🐛

* fail closed when the label check helper fails ([0e6b07d](https://github.com/AtomiCloud/nix-registry/commit/0e6b07dddfe37ae19351f7cc60e257fa1033fa5c))
* isolate each check workspace and guard render output ([f9f52b6](https://github.com/AtomiCloud/nix-registry/commit/f9f52b669a3b55bdf07933b21476a5167b49515e))
* keep render output inside the repository ([b88dadd](https://github.com/AtomiCloud/nix-registry/commit/b88daddcf4c99a88e57aa8759225aa88b92947f2))


### ⬆️ Packages Updated ⬆️

* chart-checks gains chart commands and per-policy values ([4518c46](https://github.com/AtomiCloud/nix-registry/commit/4518c4681e61fd88883c63ef04e2956c9bc23cda))

## [5.14.0](https://github.com/AtomiCloud/nix-registry/compare/v5.13.0...v5.14.0) (2026-11-14)


### 🐛 Bug Fixes 🐛

* **problemgen:** address CodeRabbit review threads ([53c750c](https://github.com/AtomiCloud/nix-registry/commit/53c750c663f78497bd6ec07dd40f1744347a2eaa))
* **problemgen:** close review gaps in lint, record, diff and packaging ([7e9962f](https://github.com/AtomiCloud/nix-registry/commit/7e9962fcc9e12ccfca6ea85533cc5c9c748a133b))
* **problemgen:** close second review gaps; add generative compile test ([48bc363](https://github.com/AtomiCloud/nix-registry/commit/48bc3634c4d7271ff91a2e0c23f93f06a284cdd3))
* **problemgen:** contain manifest deletions; third review fixes ([b3eec4e](https://github.com/AtomiCloud/nix-registry/commit/b3eec4ed163a1541120992fe02ebb948a5c4ccf6)), closes [#64](https://github.com/AtomiCloud/nix-registry/issues/64)
* **problemgen:** guard every write path; one origin rule everywhere ([cf39df7](https://github.com/AtomiCloud/nix-registry/commit/cf39df722a33fb86c1726c4a2cdfccee1495d088))


### ✨ New Packages ✨

* **problemgen:** add definition-first RFC 9457 problem generator ([30fb535](https://github.com/AtomiCloud/nix-registry/commit/30fb5358890b598edae7b98ddbe662cdac9a9b73))


### ⬆️ Packages Updated ⬆️

* **problemgen:** portal at run time; six more generics ([402d065](https://github.com/AtomiCloud/nix-registry/commit/402d06504b276d9d441b700d77cd3a996b499cea))

## [5.13.0](https://github.com/AtomiCloud/nix-registry/compare/v5.12.0...v5.13.0) (2026-11-09)


### 🐛 Bug Fixes 🐛

* **drv:** carry root required spec into wrapped CRD ([c1b7aef](https://github.com/AtomiCloud/nix-registry/commit/c1b7aefff8ef91a6cef93c91879487ccccbb1133))


### ✨ New Packages ✨

* **chart-checks:** add offline manifest validation tool ([29613b4](https://github.com/AtomiCloud/nix-registry/commit/29613b4453ba760db956d7ebebc9a122dbc3785f))

## [5.12.0](https://github.com/AtomiCloud/nix-registry/compare/v5.11.0...v5.12.0) (2026-11-06)


### 🐛 Bug Fixes 🐛

* **drv:** trim gorelease comments ([2c6b3d6](https://github.com/AtomiCloud/nix-registry/commit/2c6b3d6cd1aae311915ad30caa1a43ee362cf16f))


### ✨ New Packages ✨

* **gorelease:** add golang.org/x/exp/cmd/gorelease ([fc32ede](https://github.com/AtomiCloud/nix-registry/commit/fc32edea386390eb8bccc889252e657c8df0dafa))

## [5.11.0](https://github.com/AtomiCloud/nix-registry/compare/v5.10.0...v5.11.0) (2026-11-03)


### ⬆️ Packages Updated ⬆️

* **patch:** bump go to 1.26.10 ([4135e27](https://github.com/AtomiCloud/nix-registry/commit/4135e27470551cf4d968dd01bc6fc7a169e624df))

## [5.10.0](https://github.com/AtomiCloud/nix-registry/compare/v5.9.1...v5.10.0) (2026-11-02)


### ✨ New Packages ✨

* **buildBunCli:** add reusable bun-compiled CLI builder ([302e49a](https://github.com/AtomiCloud/nix-registry/commit/302e49a0d7cbcd3591233af3662b75aa4cefe6ec))


### Documentation Updates

* point BunWrapper test command at the fixture package ([1e0c3ea](https://github.com/AtomiCloud/nix-registry/commit/1e0c3ea1622827c1d0fcdfcfd24474e44d0f0d8f))

## [5.9.1](https://github.com/AtomiCloud/nix-registry/compare/v5.9.0...v5.9.1) (2026-10-31)


### 🐛 Bug Fixes 🐛

* symlink bundle tools instead of copying them ([bd2a19e](https://github.com/AtomiCloud/nix-registry/commit/bd2a19e8fd4295f7d7a9d61391f14ffae9f1d39e)), closes [#98](https://github.com/AtomiCloud/nix-registry/issues/98)

## [5.9.0](https://github.com/AtomiCloud/nix-registry/compare/v5.8.0...v5.9.0) (2026-10-30)


### ⬆️ Packages Updated ⬆️

* **minor:** bump cyanprint to 4.10.1 ([1e45a06](https://github.com/AtomiCloud/nix-registry/commit/1e45a0622b502d6efbcaf16304b1908ff135feeb))

## [5.8.0](https://github.com/AtomiCloud/nix-registry/compare/v5.7.1...v5.8.0) (2026-10-30)


### 🐛 Bug Fixes 🐛

* **drv:** skip dlint release-gating only when its key is absent ([8ee42fc](https://github.com/AtomiCloud/nix-registry/commit/8ee42fcdd477dcffe05afa62bc7a2b588fe1513f))


### ✨ New Packages ✨

* **dlint:** add the release-gating check ([7dabce4](https://github.com/AtomiCloud/nix-registry/commit/7dabce4702cab27490e5fa971f28e40d713c4ca4))


### ⬆️ Packages Updated ⬆️

* **patch:** make dlint release-gating opt-in under --all-configured ([13a4485](https://github.com/AtomiCloud/nix-registry/commit/13a44857e72cdd0da325e4f180ddd5a6b4f5c2c9))

## [5.7.1](https://github.com/AtomiCloud/nix-registry/compare/v5.7.0...v5.7.1) (2026-10-30)


### 🐛 Bug Fixes 🐛

* **drv:** fetch bun script deps in a fixed-output derivation ([875d4df](https://github.com/AtomiCloud/nix-registry/commit/875d4df08aa202d55af182a9d11eff301418c9a6))
* **drv:** include bunfig.toml in the bun deps digest ([b9fa245](https://github.com/AtomiCloud/nix-registry/commit/b9fa24505bee260de52e423fafda8f380476a591))
* **drv:** re-run the bun deps install whenever its lockfile changes ([5103826](https://github.com/AtomiCloud/nix-registry/commit/5103826935da2266e2a9cbc0f4e58095de1985a6))

## [5.7.0](https://github.com/AtomiCloud/nix-registry/compare/v5.6.0...v5.7.0) (2026-08-09)


### 🐛 Bug Fixes 🐛

* **drv:** pin dotnetPackage to the fleet's SDK patch and assert it ([ddd9749](https://github.com/AtomiCloud/nix-registry/commit/ddd974995d29226230d5e6016f3eded0053c1819))


### ⬆️ Packages Updated ⬆️

* **minor:** export dotnet ecosystem tools and validator runtime ([febf715](https://github.com/AtomiCloud/nix-registry/commit/febf7153e8ccce89a7ba6bff9d576622102bf531))

## [5.6.0](https://github.com/AtomiCloud/nix-registry/compare/v5.5.0...v5.6.0) (2026-08-09)


### ⬆️ Packages Updated ⬆️

* **patch:** make dlint no-custom-derivations comment-aware ([1088bb7](https://github.com/AtomiCloud/nix-registry/commit/1088bb705ffc50665f001b72b3552b9114afad86))

## [5.5.0](https://github.com/AtomiCloud/nix-registry/compare/v5.4.0...v5.5.0) (2026-08-09)


### 🐛 Bug Fixes 🐛

* state a unit for every count in resolver-smoke's summary line ([71850ff](https://github.com/AtomiCloud/nix-registry/commit/71850ff9a55562bbbaa69455b71263ea592b8172))


### ✨ New Packages ✨

* **helm-schema:** hoist the helm schema wrapper out of helm-wrapper ([79e0d0a](https://github.com/AtomiCloud/nix-registry/commit/79e0d0aac5b582f27b6e41f425e9c6c3116c40ca))


### ⬆️ Packages Updated ⬆️

* **patch:** give resolver-smoke a complete lost-binding list mode ([0c64c81](https://github.com/AtomiCloud/nix-registry/commit/0c64c81ffb1f013339b37a81af3c7b6a5a15fba4))
* **minor:** hoist dotnet-base's cyanprint internals into the registry ([6534490](https://github.com/AtomiCloud/nix-registry/commit/65344903288483b1d04c2dc43179ae5fa2afa0b5))

## [5.4.0](https://github.com/AtomiCloud/nix-registry/compare/v5.3.0...v5.4.0) (2026-08-09)


### ⬆️ Packages Updated ⬆️

* **minor:** split infrautils/infralint into axis-pure tool bundles ([8065961](https://github.com/AtomiCloud/nix-registry/commit/80659613c68acbca0e3c0e0f94cee829f91fe816))

## [5.3.0](https://github.com/AtomiCloud/nix-registry/compare/v5.2.0...v5.3.0) (2026-08-09)


### ⬆️ Packages Updated ⬆️

* **minor:** resolver-smoke vendors atomi/nix@3 ([dc1277c](https://github.com/AtomiCloud/nix-registry/commit/dc1277c77dc24870b8adf3d1f777d726460d3d79))
* **patch:** rework resolver smoke arms for atomi/nix@3 ([eb48f36](https://github.com/AtomiCloud/nix-registry/commit/eb48f36094407c91d8e7a33881e352bd05378b88))

## [5.2.0](https://github.com/AtomiCloud/nix-registry/compare/v5.1.0...v5.2.0) (2026-08-09)


### ⬆️ Packages Updated ⬆️

* **minor:** add published resolver smoke gate ([cd09c22](https://github.com/AtomiCloud/nix-registry/commit/cd09c229165d25f517ec2516ee9bc387513554d4))
* **minor:** harden resolver smoke maintenance ([4d90535](https://github.com/AtomiCloud/nix-registry/commit/4d9053577a011513d2b478b948ef0c2904148551))

## [5.1.0](https://github.com/AtomiCloud/nix-registry/compare/v5.0.0...v5.1.0) (2026-08-07)


### ⬆️ Packages Updated ⬆️

* **minor:** toolchain-smoke runs every binary, not just resolves it ([7a4c14d](https://github.com/AtomiCloud/nix-registry/commit/7a4c14de6c90dab11a1d2e043fb99fc1cd356de1))

## [5.0.0](https://github.com/AtomiCloud/nix-registry/compare/v4.5.0...v5.0.0) (2026-08-07)


### ⚠ BREAKING CHANGES

* **major:** the action-pins config key 'trustMap' (a JSON file
classifying every action) is retired. The check now reads ONE regex,
'trustedPattern': an action matching it is trusted (major-tag pin),
everything else is non-trusted (exact SHA + tag comment). There is no
non-trusted list to maintain — not matching IS the classification, so
an action nobody thought about gets the strictest pin by default.
Harness: 142/142.

Also drops the two vae blocks (verb/application/example doc helpers)
from atomi_release.yaml, per the same owner review round.

### ⬆️ Packages Updated ⬆️

* **major:** action-pins trusts by regex, retiring the trust map ([380ebb4](https://github.com/AtomiCloud/nix-registry/commit/380ebb43ac296c8488a4713ceb7899d796fbeecf))

## [4.5.0](https://github.com/AtomiCloud/nix-registry/compare/v4.4.1...v4.5.0) (2026-08-07)


### 🐛 Bug Fixes 🐛

* **dlint:** cover lock refusal paths ([633993e](https://github.com/AtomiCloud/nix-registry/commit/633993e2854816d001fdabfbc7d6f38c87d699fa))
* **dlint:** harden lint configuration ([79d374a](https://github.com/AtomiCloud/nix-registry/commit/79d374a29d98139ebaee24ac1c90843cfdf20cfe))


### ⬆️ Packages Updated ⬆️

* **minor:** add dlint lint and nixpkgs pins ([154cfca](https://github.com/AtomiCloud/nix-registry/commit/154cfca651164e5b61a72d27cfff7ed52cde5495))
* **dlint:** flake-text assertion joins the nixpkgs-pin check ([0e0a8be](https://github.com/AtomiCloud/nix-registry/commit/0e0a8beb4779201f064a931ece2562f82978d2e8))
* **dlint:** lint alias and nixpkgs-pin check in the real tool ([0918269](https://github.com/AtomiCloud/nix-registry/commit/0918269f3a368b815f8c8bf30ec973f4d018aa2a))
* **skills-sync:** multi-runtime — runtimes list with unioned resolution ([48a4256](https://github.com/AtomiCloud/nix-registry/commit/48a4256f6f0434b9a99400d406b61e8fd75383c1))
* **minor:** replace tiers with frozen enforcer ([c04b397](https://github.com/AtomiCloud/nix-registry/commit/c04b397e0c231733067d1943b0e953ddab979ee3))
* **dlint:** retire nixpkgs-pin (owner order) ([3546851](https://github.com/AtomiCloud/nix-registry/commit/3546851812b6155d2989ace82bcca9407e4df6ba))
* **dlint:** retire workflow-policy entirely ([2648267](https://github.com/AtomiCloud/nix-registry/commit/264826782eedfb7c832e509fb21ed4e8711697c8))

## [4.4.1](https://github.com/AtomiCloud/nix-registry/compare/v4.4.0...v4.4.1) (2026-08-06)


### Documentation Updates

* **pkg:** release the corrected skills-sync wiring documentation ([6c6d340](https://github.com/AtomiCloud/nix-registry/commit/6c6d34027474532e516f9057e78a577f41c9b5ff)), closes [#77](https://github.com/AtomiCloud/nix-registry/issues/77) [#77](https://github.com/AtomiCloud/nix-registry/issues/77)
* **skills-sync:** the shipped docs still describe the revoked never-in-hooks rule ([a0421c2](https://github.com/AtomiCloud/nix-registry/commit/a0421c2a569db6f79b71c09ba54c74f7db946591))

## [4.4.0](https://github.com/AtomiCloud/nix-registry/compare/v4.3.0...v4.4.0) (2026-08-06)


### 🐛 Bug Fixes 🐛

* **skills-sync:** evaluate D1 before the git precondition can pre-empt it ([3b1490d](https://github.com/AtomiCloud/nix-registry/commit/3b1490d8e6aeeb181269eba0f867b0eb8ce8505f))
* **skills-sync:** refuse when a repository declares diene packages but names no runtime ([e2f7ea6](https://github.com/AtomiCloud/nix-registry/commit/e2f7ea68aedfefb7371495b5ed21a9e949a1e234))


### ✨ New Packages ✨

* **skills-sync:** package the vendored-skill writer and freshness check ([0cc63c5](https://github.com/AtomiCloud/nix-registry/commit/0cc63c577aee8b32baba2ca640729a4e2a0089b5))
* **skills-sync:** the writer runs at pre-commit and CI, and refuses on the INDEX ([17089d0](https://github.com/AtomiCloud/nix-registry/commit/17089d0da07fba5a1f06c202ab73fadef80bedd8))


### Documentation Updates

* **skills-sync:** write the prune reasons, and control the selection from outside ([eaac7d8](https://github.com/AtomiCloud/nix-registry/commit/eaac7d8d53a1db85ccfdc2d9193f2dccb16d8794))

## [4.3.0](https://github.com/AtomiCloud/nix-registry/compare/v4.2.0...v4.3.0) (2026-08-06)


### ⬆️ Packages Updated ⬆️

* **minor:** bump the releaser pin to v2.0.0 ([5e59bd9](https://github.com/AtomiCloud/nix-registry/commit/5e59bd93ef1e875d8984916360ef315216667be6)), closes [#9](https://github.com/AtomiCloud/nix-registry/issues/9) [#11](https://github.com/AtomiCloud/nix-registry/issues/11)

## [4.2.0](https://github.com/AtomiCloud/nix-registry/compare/v4.1.0...v4.2.0) (2026-08-06)


### 🐛 Bug Fixes 🐛

* **drv:** make the releaser version guard name its reason ([8c0c390](https://github.com/AtomiCloud/nix-registry/commit/8c0c390349ff0b1db289f377c12b7f3eb8438985))


### ⬆️ Packages Updated ⬆️

* **patch:** retarget the releaser pin to v1.3.2 ([35c62a7](https://github.com/AtomiCloud/nix-registry/commit/35c62a7e7de64e0fa41e51dfd1a53ef9399cee13))

## [4.1.0](https://github.com/AtomiCloud/nix-registry/compare/v4.0.0...v4.1.0) (2026-08-06)


### 🐛 Bug Fixes 🐛

* **releaser:** compare the whole --version output, not a grep ([a10190c](https://github.com/AtomiCloud/nix-registry/commit/a10190c3c3db6598d9296582f95149c3f936cc7b)), closes [#59](https://github.com/AtomiCloud/nix-registry/issues/59)


### ✨ New Packages ✨

* **releaser:** package AtomiCloud offline release CLI ([a930915](https://github.com/AtomiCloud/nix-registry/commit/a930915f43d8cb8242725fa9ade6e5089d674219))


### ⬆️ Packages Updated ⬆️

* **releaser:** bump the pin to v1.2.0 and assert the built bytes ([570d84a](https://github.com/AtomiCloud/nix-registry/commit/570d84a5eb89216a801b6d636ff6d065cd9c8c51))
* **releaser:** move the pin to v1.3.0 ([749c78f](https://github.com/AtomiCloud/nix-registry/commit/749c78f030974a0ae0a8dd84e853ec75a2b829a9))

## [4.0.0](https://github.com/AtomiCloud/nix-registry/compare/v3.18.0...v4.0.0) (2026-08-06)


### ❌ Removed Packages ❌

* **dlint:** retire skills-fresh to its owning tool ([5975c54](https://github.com/AtomiCloud/nix-registry/commit/5975c5410130508343b8b5413e05fc942d24df6f))

## [3.18.0](https://github.com/AtomiCloud/nix-registry/compare/v3.17.0...v3.18.0) (2026-08-06)


### ✨ New Packages ✨

* **dlint:** read the configuration from dlint.yaml ([5b89b4d](https://github.com/AtomiCloud/nix-registry/commit/5b89b4d4526e8d1f8b5daeee1e422187ade8bf86))

## [3.17.0](https://github.com/AtomiCloud/nix-registry/compare/v3.16.0...v3.17.0) (2026-08-06)


### ✨ New Packages ✨

* **dlint:** add the no-custom-derivations check ([82ab995](https://github.com/AtomiCloud/nix-registry/commit/82ab9950cbeab55837f3d303857985fc22be21e9))

## [3.16.0](https://github.com/AtomiCloud/nix-registry/compare/v3.15.0...v3.16.0) (2026-08-06)


### ✨ New Packages ✨

* **dlint:** run several checks in one invocation ([349f910](https://github.com/AtomiCloud/nix-registry/commit/349f910011bcb7e58d20318a15a89a3476051847))
* **go:** ship go 1.26.5 from the registry ([1d941c4](https://github.com/AtomiCloud/nix-registry/commit/1d941c499e2b9678c1619fee15f94a995a1ba4b6))

## [3.15.0](https://github.com/AtomiCloud/nix-registry/compare/v3.14.0...v3.15.0) (2026-08-06)


### ✨ New Packages ✨

* **dlint:** add the workflow-policy check ([c58484a](https://github.com/AtomiCloud/nix-registry/commit/c58484ac29189c9e9288a570e9ed3a87b7dcf000))


### ⬆️ Packages Updated ⬆️

* **dlint:** scope toolchain-smoke per shell ([eac6ea0](https://github.com/AtomiCloud/nix-registry/commit/eac6ea0bf25b5352dd4b98d25073e5c9111841bc))

## [3.14.0](https://github.com/AtomiCloud/nix-registry/compare/v3.13.0...v3.14.0) (2026-08-05)

## [3.13.0](https://github.com/AtomiCloud/nix-registry/compare/v3.12.0...v3.13.0) (2026-08-05)


### 🐛 Bug Fixes 🐛

* **drv:** drop the phantom skopeo declaration from infrautils ([2020713](https://github.com/AtomiCloud/nix-registry/commit/2020713791cae567e1fefae86bfa19ee1df45f0d))
* **drv:** make dlint refuse a vacuous pass on every check ([0dc4b65](https://github.com/AtomiCloud/nix-registry/commit/0dc4b659d76cec0d34f4a7ba86a7ae27b1eef556)), closes [#63](https://github.com/AtomiCloud/nix-registry/issues/63)
* **drv:** resolve the harness dlint path without masking a failed cd ([8b90402](https://github.com/AtomiCloud/nix-registry/commit/8b9040246788c5a676d7d5e73225f01f8795b1f1)), closes [#63](https://github.com/AtomiCloud/nix-registry/issues/63)
* **drv:** stop CDPATH from redirecting the harness path resolution ([134a8b3](https://github.com/AtomiCloud/nix-registry/commit/134a8b3b5cb468eada8f02c10f38e45a99e0a9ec)), closes [#63](https://github.com/AtomiCloud/nix-registry/issues/63)


### ✨ New Packages ✨

* **dlint:** add four repo-agnostic repository linters ([f0d6901](https://github.com/AtomiCloud/nix-registry/commit/f0d69018d2059c2a2d81ef14ad6d95fc337a0e4e))


### ⬆️ Packages Updated ⬆️

* **infralint:** add skopeo ([e19042e](https://github.com/AtomiCloud/nix-registry/commit/e19042e5256c3de34ed88ec43c18057e5c67a21b))

## [3.12.0](https://github.com/AtomiCloud/nix-registry/compare/v3.11.0...v3.12.0) (2026-08-05)


### ⬆️ Packages Updated ⬆️

* **infralint:** add kubeconform and kyverno ([1465e42](https://github.com/AtomiCloud/nix-registry/commit/1465e42667f006618eec8a4829559d4764c60dd3))
* **atomiutils:** add ripgrep ([40adba7](https://github.com/AtomiCloud/nix-registry/commit/40adba72e878fa7dcd929df25de9b7cba483e266))

## [3.11.0](https://github.com/AtomiCloud/nix-registry/compare/v3.10.0...v3.11.0) (2026-07-26)


### ⬆️ Packages Updated ⬆️

* **cyanprint:** upgrade to sulfone.lite v4.9.2 ([98b4c57](https://github.com/AtomiCloud/nix-registry/commit/98b4c57f251ab5434b160ce885bb47bd201fcd25)), closes [AtomiCloud/sulfone.lite#26](https://github.com/AtomiCloud/sulfone.lite/issues/26)

## [3.10.0](https://github.com/AtomiCloud/nix-registry/compare/v3.9.0...v3.10.0) (2026-07-25)


### 🐛 Bug Fixes 🐛

* **cyanprint:** keep the Bun payload by disabling strip ([5d3b53e](https://github.com/AtomiCloud/nix-registry/commit/5d3b53e5416cd0aaa5907d8b6c9a569353c454e5))


### ⬆️ Packages Updated ⬆️

* **cyanprint:** upgrade to sulfone.lite v4.9.1 ([d995a5d](https://github.com/AtomiCloud/nix-registry/commit/d995a5db021fe62757f19cc226a888aefa0935b3)), closes [AtomiCloud/sulfone.lite#24](https://github.com/AtomiCloud/sulfone.lite/issues/24)

## [3.9.0](https://github.com/AtomiCloud/nix-registry/compare/v3.8.0...v3.9.0) (2026-07-24)


### ✨ New Packages ✨

* **mmoney-cli:** package Monarch Money CLI ([5aacc81](https://github.com/AtomiCloud/nix-registry/commit/5aacc813d6e479e859a4ed538d3909da75a1c955))

## [3.8.0](https://github.com/AtomiCloud/nix-registry/compare/v3.7.0...v3.8.0) (2026-07-23)


### 🐛 Bug Fixes 🐛

* **cyanprint:** autopatchelf so glibc is in the runtime closure ([4052a7b](https://github.com/AtomiCloud/nix-registry/commit/4052a7bd5486bb3c4540887ee39a6cafaea85ac6))
* **cyanprint:** guard autopatchelf/glibc to Linux only ([1c6716a](https://github.com/AtomiCloud/nix-registry/commit/1c6716ab9e1bd64e0dd9a0a39c24d4775132d60b))


### ✨ New Packages ✨

* **obsidian_headless:** package Obsidian headless sync CLI ([30f8fc5](https://github.com/AtomiCloud/nix-registry/commit/30f8fc55338f1a5af6d8c1211c513cdce2182e90))

## [3.7.0](https://github.com/AtomiCloud/nix-registry/compare/v3.6.0...v3.7.0) (2026-07-08)


### ✨ New Packages ✨

* **codemagic-cli-tools:** add codemagic-cli-tools Python package ([f961ff3](https://github.com/AtomiCloud/nix-registry/commit/f961ff32ce5931dae8a56411eedfd1a35597aa2a))

## [3.6.0](https://github.com/AtomiCloud/nix-registry/compare/v3.5.0...v3.6.0) (2026-07-07)


### ✨ New Packages ✨

* **nsc:** add Namespace Cloud CLI (nsc) ([1eab07d](https://github.com/AtomiCloud/nix-registry/commit/1eab07da3b985afa3a0f7431e49fb6d99f2c37ce))

## [3.5.0](https://github.com/AtomiCloud/nix-registry/compare/v3.4.0...v3.5.0) (2026-07-05)


### ⬆️ Packages Updated ⬆️

* **cyanprint:** source from sulfone.lite v4.5.0 via local binWrapper ([9fecfe9](https://github.com/AtomiCloud/nix-registry/commit/9fecfe91d8dd8431a434cea73e9b72410df16d9b))
* **cyanprint:** upgrade to sulfone.lite v4.7.0 ([9372ff9](https://github.com/AtomiCloud/nix-registry/commit/9372ff9b6d644d68a6d069f97eeeb709ac859ca0))

## [3.4.0](https://github.com/AtomiCloud/nix-registry/compare/v3.3.0...v3.4.0) (2026-07-04)


### ✨ New Packages ✨

* **dashboard-linter:** package grafana/dashboard-linter v0.2.0 ([b61cb47](https://github.com/AtomiCloud/nix-registry/commit/b61cb477792b7e5c0cc4e79dee0dc2196a53184f))

## [3.3.0](https://github.com/AtomiCloud/nix-registry/compare/v3.2.0...v3.3.0) (2026-06-30)


### ⬆️ Packages Updated ⬆️

* **dn-inspect:** support .slnx solutions and standalone project mode ([a7b0118](https://github.com/AtomiCloud/nix-registry/commit/a7b011817ed6900670237c9324272c8db348534e))

## [3.2.0](https://github.com/AtomiCloud/nix-registry/compare/v3.1.0...v3.2.0) (2026-06-30)


### ⬆️ Packages Updated ⬆️

* **dn-inspect:** configurable .NET SDK, default to .NET 10 ([483c01b](https://github.com/AtomiCloud/nix-registry/commit/483c01be738610aca56327bd5b465ffd103a2026))

## [3.1.0](https://github.com/AtomiCloud/nix-registry/compare/v3.0.0...v3.1.0) (2026-06-23)


### ⬆️ Packages Updated ⬆️

* **cyanprint:** upgrade to 2.22.0 ([098001f](https://github.com/AtomiCloud/nix-registry/commit/098001f1e5644ec139d78426bd9010d96405cc0e))

## [3.0.0](https://github.com/AtomiCloud/nix-registry/compare/v2.27.0...v3.0.0) (2026-06-20)


### ⚠ BREAKING CHANGES

* **darwin-intel:** x86_64-darwin (Intel macOS) is no longer a supported
system. Intel Mac users must stay on a release <= v2.27.0.

Claude-Session: https://claude.ai/code/session_01Rio8HNDX5jrx2T34Sn2UYa

### 🐛 Bug Fixes 🐛

* **ci:** drop attic from build job, keep parallelism cap ([bbba7e4](https://github.com/AtomiCloud/nix-registry/commit/bbba7e49e8bdae8bf071b7fccd864d14a123fbc5))
* **drv:** keep codecov pyinstaller archive intact on macos ([ac08805](https://github.com/AtomiCloud/nix-registry/commit/ac088055d7480dfcb1c28efc7883a05fa37faae1))
* **ci:** serialise nix build to one job to fit cold-cache build in 8GB ([2727c3c](https://github.com/AtomiCloud/nix-registry/commit/2727c3cd7b97015a3cfc60347b0ba3f57bd97033))
* **ci:** use attic and cap parallelism to avoid cold-cache OOM ([8906a16](https://github.com/AtomiCloud/nix-registry/commit/8906a167bb4aa6de94acf88f38747796b3772ca4))


### ⬆️ Packages Updated ⬆️

* **cyanprint:** upgrade to 2.21.1, unpin from 2.20.0 ([aa9f084](https://github.com/AtomiCloud/nix-registry/commit/aa9f084261da51225fb01626e9e34af132dada6c)), closes [#88](https://github.com/AtomiCloud/nix-registry/issues/88)


### ❌ Removed Packages ❌

* **darwin-intel:** drop x86_64-darwin (Intel macOS) support ([a46bb2d](https://github.com/AtomiCloud/nix-registry/commit/a46bb2d5cc7b0d7d1bdbf630132b84c89bb80d47))

## [2.27.0](https://github.com/AtomiCloud/nix-registry/compare/v2.26.0...v2.27.0) (2026-06-10)


### ⬆️ Packages Updated ⬆️

* **gardenio:** update garden to 0.14.20 ([cfbd805](https://github.com/AtomiCloud/nix-registry/commit/cfbd805aefdfdb29d052e9304338adc1731318f6))

## [2.26.0](https://github.com/AtomiCloud/nix-registry/compare/v2.25.0...v2.26.0) (2026-06-06)


### ⬆️ Packages Updated ⬆️

* all packages to 26.05 ([3be5e32](https://github.com/AtomiCloud/nix-registry/commit/3be5e32f280968a64c757872ac19129871997357))

## [2.25.0](https://github.com/AtomiCloud/nix-registry/compare/v2.24.0...v2.25.0) (2026-04-13)


### ✨ New Packages ✨

* **pagerduty-cli:** Add PagerDuty CLI for incident management ([0547add](https://github.com/AtomiCloud/nix-registry/commit/0547add87c99b2be076d52e3150b83877f6001fa))
* **pagerduty-cli:** Add PagerDuty CLI for incident management ([3365ab8](https://github.com/AtomiCloud/nix-registry/commit/3365ab8dd4cf1b6fff1e02a3ce549efb269d029d))
* **pagerduty-cli:** Add spec and planning docs ([1567f41](https://github.com/AtomiCloud/nix-registry/commit/1567f4175b874f7675fb8ceba6398fcd984708af))
* **pagerduty-cli:** Add spec and planning docs ([fdc9c7d](https://github.com/AtomiCloud/nix-registry/commit/fdc9c7dcef65bf77b8c1f5d3e31495d0077e3a3d))

## [2.24.0](https://github.com/AtomiCloud/nix-registry/compare/v2.23.0...v2.24.0) (2026-04-12)


### ✨ New Packages ✨

- **inspect:** Add inspect CLI for entity-level code review ([de079d8](https://github.com/AtomiCloud/nix-registry/commit/de079d87024c154e2fc85de010207c30d8767cb1))

## [2.23.0](https://github.com/AtomiCloud/nix-registry/compare/v2.22.0...v2.23.0) (2026-03-29)

### ⬆️ Packages Updated ⬆️

- **cyanprint:** Update CyanPrint to 2.20.0 in nix-registry ([7669c62](https://github.com/AtomiCloud/nix-registry/commit/7669c628a4973af05a6d70171ad93eee937bf334))

## [2.22.0](https://github.com/AtomiCloud/nix-registry/compare/v2.21.0...v2.22.0) (2026-03-23)

### 🐛 Bug Fixes 🐛

- address coderabbit local review findings ([16120dc](https://github.com/AtomiCloud/nix-registry/commit/16120dca610d8549a34692a1b1a756cd552f8a81))

### ✨ New Packages ✨

- **clickup-cli:** Add @krodak/clickup-cli for ClickUp task management ([4de7b2d](https://github.com/AtomiCloud/nix-registry/commit/4de7b2da339e912e6d74293fbb313151b5406f82))

## [2.21.0](https://github.com/AtomiCloud/nix-registry/compare/v2.20.0...v2.21.0) (2026-03-17)

### ⬆️ Packages Updated ⬆️

- **cyanprint:** update CyanPrint to latest version ([3f4d441](https://github.com/AtomiCloud/nix-registry/commit/3f4d4417368ab3b2c109babca25ef7e6bd8c53e6))

## [2.20.0](https://github.com/AtomiCloud/nix-registry/compare/v2.19.0...v2.20.0) (2026-03-16)

### ⬆️ Packages Updated ⬆️

- **cyanprint:** update CyanPrint to latest version ([df9f826](https://github.com/AtomiCloud/nix-registry/commit/df9f826f22b33dadd874fac37a1744dc19879a6b))

## [2.19.0](https://github.com/AtomiCloud/nix-registry/compare/v2.18.0...v2.19.0) (2026-03-15)

### ⬆️ Packages Updated ⬆️

- **cyanprint:** update CyanPrint to latest version ([d925467](https://github.com/AtomiCloud/nix-registry/commit/d9254678fb4cdc2f599a7405782b9e976be8f237))

## [2.18.0](https://github.com/AtomiCloud/nix-registry/compare/v2.17.0...v2.18.0) (2026-03-05)

### 🐛 Bug Fixes 🐛

- address coderabbit local review findings ([11e4fc3](https://github.com/AtomiCloud/nix-registry/commit/11e4fc3ae9ff41ad68a67a869023ae1211cd1556))
- **coderabbit:** address review feedback for md-mermaid-lint ([71ae23f](https://github.com/AtomiCloud/nix-registry/commit/71ae23fbc59c8934194f9d4949cd56176309af29))

### ✨ New Packages ✨

- **bunWrapper:** add md-mermaid-lint package to nix-registry ([a9faf83](https://github.com/AtomiCloud/nix-registry/commit/a9faf83aec90a26f04d648c27acecac5a1312175))
- **bunWrapper:** implement md-mermaid-lint package with CI integration ([5527df7](https://github.com/AtomiCloud/nix-registry/commit/5527df78fcd8d627129327855e1cac85cc199d48))

### Documentation Updates

- **spec:** add task spec for CU-86ewu2krt ([a80a43a](https://github.com/AtomiCloud/nix-registry/commit/a80a43a88ccd06650328d2aecb4bd9f48aaee3fa))
- **spec:** fix path references in plan-2.md ([2978d79](https://github.com/AtomiCloud/nix-registry/commit/2978d79e77b0b2577bc7f1f2558cc33702038718))

## [2.17.0](https://github.com/AtomiCloud/nix-registry/compare/v2.16.0...v2.17.0) (2026-02-27)

### 🐛 Bug Fixes 🐛

- **ccc:** address coderabbit local review findings [CU-86ewrbfra] ([e6077e6](https://github.com/AtomiCloud/nix-registry/commit/e6077e6cba8a1ebb2a4479d621e07335fe48601b))

### ✨ New Packages ✨

- **ccc:** chat with claude code on telegram [CU-86ewrbfra] ([eac106a](https://github.com/AtomiCloud/nix-registry/commit/eac106aa45c5f8b27624037443626b9ccefdfcd5))

### Documentation Updates

- add task spec for CU-86ewrbfra ([cae8b97](https://github.com/AtomiCloud/nix-registry/commit/cae8b97981727f55e7de071bd366e2d7cd3d6c71))
- mark acceptance criteria as complete [CU-86ewrbfra] ([da958fa](https://github.com/AtomiCloud/nix-registry/commit/da958fa477524455545e23e14ad6cd1e5227985e))

## [2.16.0](https://github.com/AtomiCloud/nix-registry/compare/v2.15.0...v2.16.0) (2026-02-25)

### 🐛 Bug Fixes 🐛

- **coderabbit:** change license from unfree to MIT [CU-86ewqguc4] ([e4ac687](https://github.com/AtomiCloud/nix-registry/commit/e4ac68718d8b86cd452cdd4744d4ed537d9d469d))

### ✨ New Packages ✨

- **coderabbit:** add coderabbit-cli as binWrapper package [CU-86ewqguc4] ([733b840](https://github.com/AtomiCloud/nix-registry/commit/733b840004e30ed06f4ca46a4028b0ae456b29a1))

## [2.15.0](https://github.com/AtomiCloud/nix-registry/compare/v2.14.0...v2.15.0) (2026-02-12)

### ✨ New Packages ✨

- **happy:** lets you control AI agents from anywhere ([41ad0b0](https://github.com/AtomiCloud/nix-registry/commit/41ad0b0ca86e2ba3258cec6c386439680ceb700e))

## [2.14.0](https://github.com/AtomiCloud/nix-registry/compare/v2.13.1...v2.14.0) (2026-02-05)

### ⬆️ Packages Updated ⬆️

- **dn-inspect:** v0.2.0 allowing include and no-build flag ([7208a14](https://github.com/AtomiCloud/nix-registry/commit/7208a14ae0e2bed4355f53beba17a81f3c931fa0))

## [2.13.1](https://github.com/AtomiCloud/nix-registry/compare/v2.13.0...v2.13.1) (2026-02-05)

### 🐛 Bug Fixes 🐛

- **mirrord:** incorrect darwin-arm slug ([38fd8e7](https://github.com/AtomiCloud/nix-registry/commit/38fd8e75b302ea7a18ee19fefe9de09be2c1a24b))

## [2.13.0](https://github.com/AtomiCloud/nix-registry/compare/v2.12.0...v2.13.0) (2026-02-05)

### 🐛 Bug Fixes 🐛

- **ci:** missing check for deadcode ([c841e21](https://github.com/AtomiCloud/nix-registry/commit/c841e212899acc51629d51170f15c6f1ddaa498d))

### ✨ New Packages ✨

- **dn-inspect:** friendly jetbrains analyzer for csharp ([80c6fe4](https://github.com/AtomiCloud/nix-registry/commit/80c6fe40f5011843a11de4a9ed2fd4e959572ea2))

## [2.12.0](https://github.com/AtomiCloud/nix-registry/compare/v2.11.0...v2.12.0) (2026-02-04)

### ✨ New Packages ✨

- **deadcode:** go deadcode wrapper that fails on deadcode findings ([2d703ab](https://github.com/AtomiCloud/nix-registry/commit/2d703ab1ab57abd7e42cbfdaeb4285ade77dbbfb))
- **deadcode:** go deadcode wrapper that fails on deadcode findings ([54e5d97](https://github.com/AtomiCloud/nix-registry/commit/54e5d972c304cd26b75d27e6bf47f60b5c9716f0))

## [2.11.0](https://github.com/AtomiCloud/nix-registry/compare/v2.10.0...v2.11.0) (2026-01-21)

### 🐛 Bug Fixes 🐛

- **ci:** incorrect worktrunk ci check ([be18d23](https://github.com/AtomiCloud/nix-registry/commit/be18d23fa800b91d60fc72f6ada05ac5bd191809))

### ✨ New Packages ✨

- **worktrunk:** CLI for git worktree management ([18466aa](https://github.com/AtomiCloud/nix-registry/commit/18466aab08506f5bb7382fc367113530455c40ca))

## [2.10.0](https://github.com/AtomiCloud/nix-registry/compare/v2.9.0...v2.10.0) (2026-01-21)

### ✨ New Packages ✨

- **cliproxyapi:** extend claudecode to use any model ([cf6c1e6](https://github.com/AtomiCloud/nix-registry/commit/cf6c1e6a97a5541b76ae2608c6860eba50696ef6))

## [2.9.0](https://github.com/AtomiCloud/nix-registry/compare/v2.8.0...v2.9.0) (2026-01-21)

### ⬆️ Packages Updated ⬆️

- all packages to 25.11 ([d60809e](https://github.com/AtomiCloud/nix-registry/commit/d60809ec1a4ec9c09e354ae3611a42192a6222c3))

## [2.8.0](https://github.com/AtomiCloud/nix-registry/compare/v2.7.0...v2.8.0) (2025-11-05)

### ⬆️ Packages Updated ⬆️

- **mirrord:** to 3.171.0 ([1d8b8ae](https://github.com/AtomiCloud/nix-registry/commit/1d8b8ae4d02f31be0a20bd91d0d292ec216ccc00))

## [2.7.0](https://github.com/AtomiCloud/nix-registry/compare/v2.6.1...v2.7.0) (2025-11-04)

### 🐛 Bug Fixes 🐛

- **drv:** incorrect hash ([fbf1151](https://github.com/AtomiCloud/nix-registry/commit/fbf115191b2b0e6bdc6ffb857cbae04bae6ee264))

### ⬆️ Packages Updated ⬆️

- **garden:** from 0.13.50 to 0.14.9 ([0c2cb63](https://github.com/AtomiCloud/nix-registry/commit/0c2cb639325f7b02e40be8dbeaef9762be7a1b94))

## [2.6.1](https://github.com/AtomiCloud/nix-registry/compare/v2.6.0...v2.6.1) (2025-06-25)

### 🐛 Bug Fixes 🐛

- upgrade infrastructure and upstream ([91d5f5c](https://github.com/AtomiCloud/nix-registry/commit/91d5f5ce5c4da945fb108870234d95b1454e4ec7))

## [2.6.0](https://github.com/AtomiCloud/nix-registry/compare/v2.5.0...v2.6.0) (2025-06-12)

### ✨ New Packages ✨

- **attic:** self-hosted nix binary cache ([71f3d52](https://github.com/AtomiCloud/nix-registry/commit/71f3d52dc1cc466b267b249b6f80c67aacfb3a07))

## [2.5.0](https://github.com/AtomiCloud/nix-registry/compare/v2.4.0...v2.5.0) (2025-06-10)

### 🐛 Bug Fixes 🐛

- **toml-cli:** incorrect cargo hash ([c10b156](https://github.com/AtomiCloud/nix-registry/commit/c10b1563094ee0b51208fba538bf4f71f6409333))

### ⬆️ Packages Updated ⬆️

- **cyanprint:** to v2.1.0 ([dbd864d](https://github.com/AtomiCloud/nix-registry/commit/dbd864d406da91e5843e3a0a57cfc16b2a68b8e8))

## [2.4.0](https://github.com/AtomiCloud/nix-registry/compare/v2.3.0...v2.4.0) (2025-05-07)

### ✨ New Packages ✨

- **openapi2postmanv2:** convert openapi to postman ([f47a429](https://github.com/AtomiCloud/nix-registry/commit/f47a429e0ac7ed2adf7082e9a473879fb47d2be6))

## [2.3.0](https://github.com/AtomiCloud/nix-registry/compare/v2.2.0...v2.3.0) (2025-04-23)

### ✨ New Packages ✨

- **dotnetlint:** recursively run dotnet lint ([f3fc876](https://github.com/AtomiCloud/nix-registry/commit/f3fc876bf6b14f98d403a99bcdd2fd1ccdd7b08c))
- **helmlint:** recursively run helm lint ([bb5ca77](https://github.com/AtomiCloud/nix-registry/commit/bb5ca77a4c92a59c844c11a8eda3ea0f9296dab5))

## [2.2.0](https://github.com/AtomiCloud/nix-registry/compare/v2.1.0...v2.2.0) (2025-04-13)

### ✨ New Packages ✨

- **codecov:** Codecov CLI tool for code coverage reporting ([40f3985](https://github.com/AtomiCloud/nix-registry/commit/40f398523f167c0330c6b949b785a9931d3e139a))

## [2.1.0](https://github.com/AtomiCloud/nix-registry/compare/v2.0.1...v2.1.0) (2025-02-15)

### ⬆️ Packages Updated ⬆️

- **default:** bump for all atomi updates ([e0c3e11](https://github.com/AtomiCloud/nix-registry/commit/e0c3e1137f7a769302ecf541e0a26625d42b3aed))
- **infrauitls:** to include skopeo ([86f11e2](https://github.com/AtomiCloud/nix-registry/commit/86f11e2b08ba43ebf546fb1d9fc462052123bba3))
- **atomiutils:** update atomiutils to use include toybox ([e555f87](https://github.com/AtomiCloud/nix-registry/commit/e555f87851050ae9e3deda96d7609fe4ef0d41d3))

## [2.0.1](https://github.com/AtomiCloud/nix-registry/compare/v2.0.0...v2.0.1) (2025-02-14)

### 🐛 Bug Fixes 🐛

- **infralint:** incorrect moving binary in install script ([e056b31](https://github.com/AtomiCloud/nix-registry/commit/e056b31e97d34b088e6cd8b067140eb9abb699a7))

### ⬆️ Packages Updated ⬆️

- **atomi_release:** add patch, minor, and major version update types ([5bbf7e4](https://github.com/AtomiCloud/nix-registry/commit/5bbf7e4dde01889f61a5387e376161d3adda55b9))
- **infrautils:** include opentofu ([c4a152f](https://github.com/AtomiCloud/nix-registry/commit/c4a152f1845f25b1f384f93a3a3ed53e29db337e))
- **atomiutils:** include tar, awk, gomplate ([e9218da](https://github.com/AtomiCloud/nix-registry/commit/e9218da74ffe00e1eda590b1a62c388a47aee329))
- **infralint:** include terraform tools ([69942b0](https://github.com/AtomiCloud/nix-registry/commit/69942b0c8f52bf24d5aa84f76e52c5b7aec2c318))

## [2.0.0](https://github.com/AtomiCloud/nix-registry/compare/v1.2.0...v2.0.0) (2025-02-02)

### ✨ New Packages ✨

- **infra:** infralint and infrautils, bundling of infra related tools ([0dd96d5](https://github.com/AtomiCloud/nix-registry/commit/0dd96d58808c6f68d2b2e5cb103c99f4d882e5d2))

### ⬆️ Packages Updated ⬆️

- **sg:** update sg to 0.11.0 ([c2097c8](https://github.com/AtomiCloud/nix-registry/commit/c2097c8f683c5c886f49b3f34b122d58b3418996))

## [1.2.0](https://github.com/AtomiCloud/nix-registry/compare/v1.1.0...v1.2.0) (2025-01-29)

### ✨ New Packages ✨

- **garden:** Automation for Kubernetes development and testing ([1674072](https://github.com/AtomiCloud/nix-registry/commit/1674072ca9c98e2be23efb32da13d9a4a9fc4df8))

## [1.1.0](https://github.com/AtomiCloud/nix-registry/compare/v1.0.5...v1.1.0) (2025-01-29)

### ✨ New Packages ✨

- **atomiutils:** extend version of coreutils for atomicloud ([0df3c5a](https://github.com/AtomiCloud/nix-registry/commit/0df3c5a5f15f11f5f9b967db783b9bea018cb001))

## [1.0.5](https://github.com/AtomiCloud/nix-registry/compare/v1.0.4...v1.0.5) (2025-01-28)

### 🐛 Bug Fixes 🐛

- **drv:** include cyanprint back into registry ([7aea611](https://github.com/AtomiCloud/nix-registry/commit/7aea611df762f100156532eeade6d3f699deaf1e))

## [1.0.4](https://github.com/AtomiCloud/nix-registry/compare/v1.0.3...v1.0.4) (2025-01-28)

### 🐛 Bug Fixes 🐛

- **drv:** temp rm cyanprint to remove ref to old atomi ([b2e7f50](https://github.com/AtomiCloud/nix-registry/commit/b2e7f5026b4a83ad04ffb6b3332071229847a6b7))

## [1.0.3](https://github.com/AtomiCloud/nix-registry/compare/v1.0.2...v1.0.3) (2025-01-22)

### 🐛 Bug Fixes 🐛

- **drv:** self reference to remove dependency on old atomi ([1cb3ab0](https://github.com/AtomiCloud/nix-registry/commit/1cb3ab060a9be7ed6a4a665aec0ab05ea9329d20))

## [1.0.2](https://github.com/AtomiCloud/nix-registry/compare/v1.0.1...v1.0.2) (2025-01-09)

### 🐛 Bug Fixes 🐛

- check pkgs ([9d0be4a](https://github.com/AtomiCloud/nix-registry/commit/9d0be4a230b5153a288f817543383e01475bc24a))
- ci failing ([aee3a40](https://github.com/AtomiCloud/nix-registry/commit/aee3a409eb88f0a17350e826ce818d9614ef0fde))
- improve CI to check build ([56ece41](https://github.com/AtomiCloud/nix-registry/commit/56ece417b5f1f53b6fe5fdfacd8d6e30c9fc29cd))

## [1.0.1](https://github.com/AtomiCloud/nix-registry/compare/v1.0.0...v1.0.1) (2025-01-09)

### 🐛 Bug Fixes 🐛

- sg incorrect binding ([1db974d](https://github.com/AtomiCloud/nix-registry/commit/1db974d33ee410c6916befbb1dfd56e312bc6a83))

## 1.0.0 (2025-01-04)

### 🐛 Bug Fixes 🐛

- prettier styling ([cf43f73](https://github.com/AtomiCloud/nix-registry/commit/cf43f73b71b8fa213fff11de2976efa15f75edc4))

### ✨ New Packages ✨

- initial commit ([cbaaa38](https://github.com/AtomiCloud/nix-registry/commit/cbaaa38b3e596bd6fd92ed5d05b45a39ed3f8ba6))

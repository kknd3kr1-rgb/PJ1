# 버그 신고 안내 글 (스팀 토론 고정글 초안)

2026-12-28, 세션 4. 출시할 때 스팀 토론에 올려 고정할 글입니다. 올리는 것은 사용자가 합니다.
`[게임]`, `[회사]`, `[제품]` 은 이름이 정해지면 바꿉니다. 저장 자리는 계정별 저장 폴더가 들어간 뒤의 기준입니다.

---

## 한국어

**제목: 버그 신고하는 법**

버그를 알려 주셔서 고맙습니다. 아래 양식대로 새 글을 써 주시면 원인을 훨씬 빨리 찾을 수 있습니다. 다 채우지 못하셔도 괜찮습니다.

**1. 이 양식을 복사해 채워 주세요**

```
게임 버전 (첫 화면 오른쪽 아래의 "버전 …"):
무슨 일이 있었나요:
원래 어떻게 되어야 하나요:
어떻게 하면 다시 생기나요 (한 단계씩):
얼마나 자주 생기나요 (늘 / 가끔 / 한 번):
판 설정 (본 게임·전투 연습·연습 미션, 팀 수, 맵 크기, 난이도):
윈도우 버전:
CPU / 그래픽 카드 / 메모리:
그래픽 품질과 해상도:
```

컴퓨터 사양은 스팀의 "도움말 > 시스템 정보"에서 볼 수 있습니다. 필요한 줄만 옮겨 적어 주세요.

**2. 파일을 함께 보내 주시면 큰 도움이 됩니다**

`Win` + `R` 을 누르고 아래 주소를 붙여 넣으면 폴더가 열립니다.

```
%USERPROFILE%\AppData\LocalLow\[회사]\[제품]
```

| 이런 문제라면 | 이 파일 |
|---|---|
| 오류가 났거나 게임이 꺼졌다 | `Logs` 폴더에서 가장 최근의 `error_날짜_시각.txt` |
| 위 파일이 없다 | `Player.log`. 게임을 다시 켠 뒤라면 `Player-prev.log` |
| 어떤 판에서만 생긴다 | 숫자 이름 폴더 안의 `Saves` 에서 그 판의 저장 파일 (`.pj1`) |

- 숫자 이름 폴더는 스팀 계정마다 하나씩 생깁니다. 스팀 없이 켰다면 `Saves` 가 바로 보입니다.
- `emergency.pj1` 은 판을 하다 오류가 났을 때 게임이 스스로 남긴 비상 저장입니다. 있으면 이것을 먼저 보내 주세요.
- `auto.pj1` 은 자동 저장입니다. 다음 자동 저장 때 덮어써지므로 먼저 다른 곳에 복사해 두세요.
- 파일은 옮기지 말고 **복사**해서 보내 주세요. 파일 공유 서비스에 올리고 글에 링크를 적으시면 됩니다.

**3. 올리기 전에 개인정보를 확인해 주세요**

토론 글은 누구나 볼 수 있습니다.

- `error_….txt` 에서는 윈도우 사용자 이름과 사용자 폴더 주소를 게임이 지웁니다. 그래도 올리기 전에 한 번 훑어봐 주세요.
- `Player.log` 와 `Player-prev.log` 에는 **윈도우 사용자 이름이 남아 있을 수 있습니다.** 메모장에서 이름을 찾아 지운 뒤 올려 주세요.
- 저장 파일에는 저장할 때 직접 적은 이름이 들어 있습니다.
- 숫자 이름 폴더의 숫자는 스팀 계정 번호입니다. 폴더를 통째로 올리지 말고 필요한 파일만 골라 주세요.
- 비밀번호, 이메일, 결제 정보는 묻지 않습니다. 그런 것을 묻는 사람이 있으면 답하지 마세요.

**먼저 해 보실 것**

- 게임이 꺼졌다면 다시 켜서 "이어하기"를 누르거나, "불러오기"에서 "비상 저장"을 찾아보세요.
- 스팀 라이브러리에서 게임을 오른쪽 클릭하고 "속성 > 설치된 파일"에서 파일 무결성을 확인해 보세요.
- 화면이 끊기면 "설정 > 그래픽"에서 품질을 낮추거나 그림자를 꺼 보세요.
- 업데이트 뒤에 예전 저장이 열리지 않는다면 저장 형식이 바뀐 것일 수 있습니다. 업데이트 안내를 먼저 봐 주세요.

---

## English

**Title: How to report a bug**

Thank you for reporting a bug. Start a new post using the form below, and we can track down the cause much faster. It's fine if you can't fill in everything.

**1. Copy this form and fill it in**

```
Game version ("Version …" at the bottom right of the title screen):
What happened:
What you expected to happen:
Steps to make it happen again:
How often it happens (always / sometimes / once):
Match settings (Main Game, Battle Practice or Training Missions; teams, map size, difficulty):
Windows version:
CPU / graphics card / memory:
Graphics quality and resolution:
```

You can find your PC specs in Steam under Help > System Information. Please copy only the lines you need.

**2. Files help a lot**

Press `Win` + `R` and paste this address to open the folder.

```
%USERPROFILE%\AppData\LocalLow\[회사]\[제품]
```

| If this is the problem | Send this file |
|---|---|
| An error occurred or the game closed | The newest `error_date_time.txt` in the `Logs` folder |
| There is no such file | `Player.log`, or `Player-prev.log` if you have started the game again since |
| It only happens in one match | That match's save file (`.pj1`), in `Saves` inside the folder with a number for a name |

- There is one numbered folder for each Steam account. If you started the game without Steam, `Saves` is right there instead.
- `emergency.pj1` is a save the game makes by itself when an error occurs during a match. If you have one, please send it first.
- `auto.pj1` is the autosave. The next autosave overwrites it, so copy it somewhere else first.
- Please **copy** the files, don't move them. Upload them to a file sharing service and put the link in your post.

**3. Check for personal information before you post**

Anyone can read the discussions.

- The game removes your Windows user name and user folder from `error_….txt`. Please still look it over before you post it.
- `Player.log` and `Player-prev.log` **may contain your Windows user name.** Open them in Notepad, search for your name and delete it first.
- Save files contain the names you typed when saving.
- The number in the folder name is your Steam account number. Please pick out only the files we need instead of uploading the whole folder.
- We will never ask for your password, email address or payment details. If someone does, don't answer.

**Things to try first**

- If the game closed, start it again and choose Continue, or look for "Emergency Save" under Load Game.
- In your Steam library, right-click the game and verify the game files under Properties > Installed Files.
- If the game stutters, lower the quality or turn off shadows in Settings > Graphics.
- If an old save won't open after an update, the save format may have changed. Please check the update notes first.

---

## 올리기 전에 볼 것 (Claude 용)

- [ ] `[회사]`, `[제품]` 을 실제 폴더 이름으로 바꾼다. 영어 글에도 있다.
- [ ] 계정별 저장 폴더(cloud-folder)가 출시 빌드에 들어갔는지 확인한다. 안 들어갔으면 숫자 폴더 이야기를 뺀다.
- [ ] 출시 빌드에서 `Player.log` 와 `Player-prev.log` 가 실제로 그 자리에 생기는지 본다. 지금은 설정(usePlayerLog 켬)과 유니티의 보통 동작을 보고 적었다.
- [ ] 스팀 메뉴 이름(시스템 정보, 파일 무결성)과 토론 글에 파일을 붙일 수 있는지를 실제 스팀에서 확인한다. 아직 확인하지 않았다.
- [ ] 첫 화면 오른쪽 아래의 "버전 1.0.0" 이 빌드할 때 정한 버전과 같은지 본다. 실제 버전을 보이는 고침(drafts-session4-version)은 다음 묶음에 들어간다.
- 비상 저장은 게임이 오류를 알아챈 때만 한 실행에 한 번 남는다. 게임이 갑자기 통째로 꺼지면 남지 않으므로 자동 저장(5분마다)이 마지막이다.
- 저장 파일은 같은 저장 형식의 게임에서만 열린다. 받은 저장을 열려면 신고한 게임 버전과 같은 빌드가 필요하다.

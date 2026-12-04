# Testing Planning Center and SongSelect (phase 6e)

The Live Output PC needs the internet for Planning Center. Nothing is ever changed in Planning Center; NEXORA only reads.

## 1. Connect Planning Center (admin, Settings › Lyrics & CCLI)
1. Sign in at https://api.planningcenteronline.com/oauth/applications and, under **Personal Access Tokens**, make one.
   Copy its **Application ID** and **Secret**.
2. Paste both, press **Connect**. Within a few seconds the status shows "Connected" and your service types.
3. Type the secret wrong on purpose: the status says Planning Center did not accept it. Then put it right.
4. The secret stays on the Live Output PC; other PCs only see the first characters of the ID.

## 2. Bring a plan in (any operator except trainees)
1. Top bar › service order › **From Planning Center**. Pick the service type and the coming plan, press **Use this plan**.
2. Check the order on the left:
   - Headers become headings.
   - Songs are found in the library by CCLI number first, then by title. A song that is not in the library is added
     with the words kept in the Planning Center arrangement (and its order, as an arrangement of the same name).
   - A song with no words anywhere shows as "(missing song)"; the message under the button says which.
   - "Scripture reading: John 3:16-18" items come in as Scripture; media items match a media bin file by title.
   - Everything else (Welcome, Offering…) comes in as a heading with its description as a note.
3. Press **Save service order** if you change anything. The order is the same on every PC, as before.

## 3. SongSelect files (Song Lyrics › Import)
1. On songselect.ccli.com, open a song and download the lyrics (.txt) or the .usr file.
2. In Song Lyrics press Import and pick one or more files, or a folder. Title, authors, copyright and the CCLI
   number come in, so the CCLI report counts the song.
3. CCLI keeps its direct SongSelect connection for partner programs, so NEXORA reads the downloaded files.

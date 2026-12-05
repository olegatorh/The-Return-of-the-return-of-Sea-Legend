Optional folder. Put here *.patch files (UTF-8): small edits of ORIGINAL script files that do not replace the whole file, so that several mods can
change the same dialog together (a PROGRAM/ copy of a file lets only one mod win; patches stack). Delete this folder if the mod does not need it.
Full description: docs/MODDING.md, section "Патчі скриптів". This README is not a patch (only files named *.patch are read).

Example: mods/<id>/patches/tavern.patch that adds one answer and one node to the common tavern dialog
(the anchor is a line of the original, it may be Russian; the text you insert may be Ukrainian):

    @@ note: a barman tip about wanted pirates
    @@ file: DIALOGS/Common_Tavern.c
    @@ find: Link.l2 = "Есть тут одно дело...";
    @@ insert-after:
    			Link.l3 = "Чув щось про розшукуваних піратів?";
    			Link.l3.go = "my_tip";
    @@ find: case "quest lines":
    @@ insert-before:
    		case "my_tip":
    			d.Text = "Кажуть, на Антигуа бачили Чорного Їжака.";
    			Link.l1 = "Дякую.";
    			Link.l1.go = "exit";
    		break;

Rules in short:
  @@ file: <path relative to PROGRAM>     which original file the following edits are for (case does not matter, / or \)
  @@ find: <line(s)>                      the anchor: whole original lines (compared without leading / trailing spaces and ignoring CR/LF);
                                          the text may start on the same line or on the lines below
  @@ occurrence: N                        optional, right after find: take the Nth match (default: the anchor must match exactly once)
  @@ insert-after: / @@ insert-before: / @@ replace:    the new lines (indentation is kept); "replace" with nothing = delete the anchor lines
  @@ end                                  optional end of an edit; @@ note: <text> is a comment; a text line that must start with "@@" is written "\@@"
If an anchor is not found or is ambiguous the edit is skipped, the game goes on with the original text and logs "[mods] <id>: patch <file>: anchor not found / ambiguous".

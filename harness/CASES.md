# What is tested, function by function

Every function of SOKOL has cases for the **intended use** and for **beginners and misuse**. Names in the form `h_ui.Layout.test_menus` are automatic cases; run one with `--only`.
`M01` and so on are missions that an agent does by hand (AGENT.md, section 6). `python harness/run.py --list` prints a description of every case, `python harness/run.py --check` checks that this list is complete.

## The harness itself

| Check | Case |
|---|---|
| planted mistakes in a window are found | `h_self.Checks.test_finds_planted_mistakes` |
| planted mistakes in a row of tabs are found | `h_self.Checks.test_finds_planted_mistakes_in_tabs` |
| a good window gives no alarm | `h_self.Checks.test_is_silent_about_a_good_window` |
| a changed file is noticed | `h_self.Checks.test_notices_changed_files` |

## Commands on the server

| Function | Intended use | Beginners and misuse |
|---|---|---|
| help | `h_commands.Help.test_help` | `h_commands.Help.test_wrong_command`, `h_commands.Help.test_inner_commands` |
| `check` | `h_commands.Check.test_usual`, `h_commands.Check.test_asks_for_the_folder` | `h_commands.Check.test_same_folder_written_differently`, `h_commands.Check.test_quote_after_a_backslash`, `h_commands.Check.test_mistakes`, `h_commands.Check.test_empty_folder`, `h_commands.Check.test_interrupted` |
| `setup`, first time | `h_commands.Usual.test_whole_life`, `h_commands.Usual.test_with_sova`, M01 | `h_commands.Novice.test_wrong_answers`, `h_commands.Novice.test_wrong_words_after_a_command`, `h_commands.Novice.test_window_closed_in_the_middle`, `h_commands.Novice.test_two_setups_at_once`, `h_commands.Novice.test_started_from_strange_places`, `h_commands.Novice.test_program_is_read_only`, M02 |
| `setup`, change and update | `h_commands.Usual.test_whole_life` | `h_commands.Novice.test_damaged_settings`, `h_commands.Novice.test_port_is_taken` |
| `status` | `h_commands.Usual.test_whole_life`, `h_commands.Usual.test_with_sova` | `h_commands.Help.test_not_installed`, `h_commands.Novice.test_service_played_with`, `h_commands.Novice.test_port_is_taken`, M03 |
| `allow`, `password` | `h_commands.Usual.test_whole_life`, `h_commands.Novice.test_code_and_password` | `h_commands.Novice.test_wrong_words_after_a_command`, `h_commands.Novice.test_without_rights` |
| settings on the page, the password | `h_commands.Usual.test_whole_life`, part `ordinary` (`test_search.py`, class Settings; `test_page.py` in the build) | `h_commands.Novice.test_wrong_answers`, `h_commands.Novice.test_code_and_password`, M01 |
| `uninstall` | `h_commands.Usual.test_whole_life` | `h_commands.Novice.test_uninstall_by_mistake`, `h_commands.Help.test_not_installed` |
| rights | part `ordinary` (`test_service.py`) | `h_commands.Novice.test_without_rights` |
| starts again after a crash | part `ordinary` (`test_service.py`) | `h_commands.Novice.test_service_played_with` |
| starts after a restart of the computer | M10 | M10 |

## The list of files

| Function | Intended use | Beginners and misuse |
|---|---|---|
| new, changed, renamed, moved, deleted | `h_server.Files.test_explorer`, `h_server.Files.test_zip_and_mirror`, part `ordinary` (`test_list.py`) | `h_server.Files.test_mistakes_with_folders`, `h_server.Files.test_strange_files` |
| together with Office and CAD | `h_server.Files.test_office_and_cad_leftovers`, M06 | M06 |
| does not disturb other programs | `h_server.Files.test_does_not_disturb_others` | part `ordinary` (`test_list.py`) |
| nightly check, lost notices, disk away | part `ordinary` (`test_list.py`) | part `ordinary` (`test_list.py`) |
| stays small and quick | `h_server.Endurance.test_stays_small` | `h_server.OtherApps.test_thirty_people` |

## Searching

| Function | Intended use | Beginners and misuse |
|---|---|---|
| words, numbers, `!`, `"..."`, `*` | `h_server.Finding.test_searches` (who = usual in `searches.json`) | `h_server.Finding.test_searches` (who = novice), `h_window.Novice.test_strange_words`, M04 |
| results while typing | `h_server.Finding.test_typed_letter_by_letter` | `h_window.Novice.test_impatient` |
| endings that are not shown | `h_window.Usual.test_hides_a_kind`, `h_ui.Layout.test_hidden_files_at_the_bottom`, part `ordinary` (`test_pc.py`, `test_search.py`) | `h_window.Novice.test_hides_too_much`, M05 |
| kinds of files | `h_window.Usual.test_kinds` | `h_monkey.Monkey.test_random_person` |

## The window

| Function | Intended use | Beginners and misuse |
|---|---|---|
| first start, settings | part `ordinary` (`test_pc.py`) | `h_window.FirstStart.test_wrong_addresses`, `h_window.FirstStart.test_closed_without_an_answer`, `h_window.FirstStart.test_another_program_answers`, `h_window.FirstStart.test_server_that_does_not_exist`, `h_window.Novice.test_damaged_settings`, M05 |
| search and open | `h_window.Usual.test_a_working_day`, `h_window.Usual.test_open_five`, M07 | `h_window.Novice.test_impatient`, `h_window.Novice.test_clicks_on_nothing`, `h_window.Novice.test_file_is_gone`, `h_window.Novice.test_no_connection_to_the_folder` |
| open the folder | `h_window.Usual.test_open_folder` | M05 |
| copy, choose several | part `ordinary` (`test_pc.py`), M08 | part `ordinary` (`test_pc.py`), M08 |
| columns: show, hide, move, sort | part `ordinary` (`test_pc.py`), `h_ui.Layout.test_kinds_and_titles` | `h_window.Novice.test_columns_played_with` |
| only one window | part `ordinary` (`test_pc.py`) | `h_window.Novice.test_started_ten_times` |
| server away and back | part `ordinary` (`test_pc.py`) | `h_window.Novice.test_server_away_while_working` |
| anything at random | | `h_monkey.Monkey.test_random_person` |

## Tabs and the title bar (since version 0.2.0)

| Function | Intended use | Beginners and misuse |
|---|---|---|
| each tab keeps its own words, list and choice | `h_tabs.Usual.test_a_day_with_tabs`, part `ordinary` (`test_pc.py`) | `h_tabs.Novice.test_impatient`, M12 |
| open, close, bring back | part `ordinary` (`test_pc.py`) | `h_tabs.Novice.test_closes_too_much`, `h_tabs.Novice.test_wrong_tab_closed`, `h_tabs.Novice.test_a_key_is_held`, `h_tabs.Novice.test_too_many` |
| move a tab | part `ordinary` (`test_pc.py`) | `h_tabs.Novice.test_drags_everywhere` |
| new files show up in a tab that was not in front | `h_tabs.Usual.test_news_in_another_tab` | `h_tabs.Novice.test_server_away` |
| the tabs are there again after a new start | `h_tabs.Usual.test_after_a_new_start` | `h_tabs.Novice.test_strange_searches_in_tabs`, part `ordinary` (`test_pc.py`) |
| move, maximize, minimize, close the window; its menu | `h_tabs.Usual.test_the_window_is_moved`, part `ordinary` (`test_pc.py`) | `h_tabs.Novice.test_double_clicks_on_a_tab`, M12 |
| placing windows in Windows 11, two screens, strong contrast | M12 | M12 |

## Text and buttons stay in their place

| What | Case |
|---|---|
| nothing outside the window, nothing over something else, every text fits, at seven sizes | `h_ui.Layout.test_every_size` |
| the window cannot be made too small | `h_ui.Layout.test_smaller_than_allowed` |
| box and kinds stay where they are while the size changes; in a narrow window one button | `h_ui.Layout.test_the_top_row_stays_in_place` |
| every message in the window, in the smallest and the usual size | `h_ui.Layout.test_every_state` |
| all kinds and all column titles with their arrows | `h_ui.Layout.test_kinds_and_titles` |
| menus, also in the corner of the screen | `h_ui.Layout.test_menus` |
| very long names of files and folders | `h_ui.Layout.test_long_names` |
| questions (message boxes) | `h_ui.Layout.test_message_boxes` |
| settings, also with a mistake and with a very long address | `h_ui.FirstStart.test_settings` |
| a long name of a server that is away | `h_ui.FirstStart.test_long_server_name` |
| bigger letters in Windows | `h_ui.BigLetters.test_125_percent`, `h_ui.BigLetters.test_150_percent`, `h_ui.BigLetters.test_200_percent` |
| another scaling of the screen | M09 |
| screen reader and Tab key | `h_ui.ForEverybody.test_names_for_a_screen_reader`, `h_ui.ForEverybody.test_tab_key` |
| tabs, + and arrow never over each other or under the buttons of the window, with 1, 3 and 12 tabs at seven sizes | `h_tabs.Places.test_every_size` |
| the same with bigger letters | `h_tabs.Places.test_big_letters` |
| menu of a tab, menu with 50 tabs | `h_tabs.Places.test_menus` |
| colors: words can be read, the tab in front is clear | `h_tabs.Places.test_colors` |
| while somebody plays with it | `h_monkey.Monkey.test_random_person` |

## Other apps

| App | Intended use | Beginners and misuse |
|---|---|---|
| SOVA (imitation) | `h_server.WithSova.test_a_day`, `h_server.WithSova.test_the_document_is_enough`, `h_commands.Usual.test_with_sova` | `h_server.WithSova.test_a_day` (wrong key, lost answers, restarts), part `ordinary` (`test_list.py`) |
| DETEL, KOS, GNEZDO as apps that ask SOKOL | `h_server.OtherApps.test_an_app_as_it_should_be`, `h_server.OtherApps.test_the_agreement` | `h_server.OtherApps.test_a_beginner_writes_an_app`, `h_server.OtherApps.test_bad_connections`, `h_server.OtherApps.test_thirty_people` |
| AI over MCP | `h_server.Ai.test_a_conversation`, M11 | `h_server.Ai.test_an_ai_makes_mistakes`, `h_server.Ai.test_names_are_only_data`, `h_server.Ai.test_not_too_much` |
| Explorer | `h_server.Files.test_explorer`, `h_window.Usual.test_open_folder` | M08 |
| AutoCAD, GstarCAD, Office, Outlook, antivirus | M06, M07, M08 | M06, M07, M08 |

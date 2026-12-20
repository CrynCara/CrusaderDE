"""Exercise game discovery without Python packages, a Steam install or any conversion."""
from importlib.util import module_from_spec, spec_from_file_location
from pathlib import Path
import sys
from tempfile import TemporaryDirectory
import unittest
from unittest.mock import Mock, patch


# convert.py initializes colour profiles on import. Stub only its non-stdlib dependencies.
here = Path(__file__).resolve().parent
spec = spec_from_file_location("convert", here / "convert.py")
convert = module_from_spec(spec)
stubs = {name: Mock() for name in ("numpy", "PIL", "palisade_art", "surroundings", "texconv", "gamefiles")}
with patch.dict(sys.modules, stubs), patch.object(sys, "path", sys.path.copy()), patch.object(sys, "dont_write_bytecode", True):
    spec.loader.exec_module(convert)


class DiscoveryTests(unittest.TestCase):
    def setUp(self):
        tmp = TemporaryDirectory(dir=here)
        self.addCleanup(tmp.cleanup)
        self.root = Path(tmp.name)
        self.libraries = []
        self.enterContext(patch.object(convert, "steam_folders", return_value=self.libraries))
        self.enterContext(patch.object(sys, "argv", ["convert.py"]))
        self.terminal = self.enterContext(patch.object(sys, "stdin", Mock()))
        self.terminal.isatty.return_value = True
        self.ask = self.enterContext(patch("builtins.input", side_effect=AssertionError("unexpected prompt")))
        self.enterContext(patch("builtins.print"))

    def install(self, app, name, complete=True):
        library = self.root / name
        self.libraries.append(str(library))
        steam = library / "steamapps"
        game = steam / "common" / "Game"
        game.mkdir(parents=True)
        (steam / f"appmanifest_{app}.acf").write_text('"installdir"  "Game"', encoding="utf-8")
        if complete:
            (game / "Game_Data").mkdir()
            (game / "Game_Data" / "resources.assets").touch()
        return game

    def test_stale_install_does_not_hide_the_next_library(self):
        self.install(convert.CRUSADER_APP, "old", complete=False)
        current = self.install(convert.CRUSADER_APP, "new")
        self.assertEqual(convert.find_game(convert.CRUSADER_APP), str(current))

    def test_detected_games_need_no_input_and_invalid_explicit_path_is_not_replaced(self):
        current = self.install(convert.CRUSADER_APP, "current")
        self.install(convert.STRONGHOLD_APP, "other")
        with patch.object(convert, "find_output", return_value=None) as output:
            with self.assertRaisesRegex(SystemExit, "Mod folder"):
                convert.main()
            output.assert_called_once_with(str(current))
        sys.argv.extend(["--stronghold", str(self.root / "mistyped")])
        with self.assertRaisesRegex(SystemExit, "Use --stronghold"):
            convert.main()

    def test_unreadable_game_folder_does_not_hide_the_next_library(self):
        first = self.install(convert.CRUSADER_APP, "unreadable")
        current = self.install(convert.CRUSADER_APP, "current")
        listdir = convert.os.listdir

        def restricted(path):
            if Path(path) == first:
                raise PermissionError(path)
            return listdir(path)

        with patch.object(convert.os, "listdir", side_effect=restricted):
            self.assertEqual(convert.find_game(convert.CRUSADER_APP), str(current))

    def test_missing_game_retries_and_accepts_quoted_paths_without_a_shell(self):
        game = self.install(convert.CRUSADER_APP, "Über & Spiele")
        self.libraries.clear()
        self.install(convert.STRONGHOLD_APP, "other")
        self.ask.side_effect = [str(self.root / "missing"), f'  "{game}"  ']
        with patch.object(convert, "find_output", return_value=None) as output:
            with self.assertRaisesRegex(SystemExit, "Mod folder"):
                convert.main()
        output.assert_called_once_with(str(game))
        self.assertEqual(self.ask.call_count, 2)

    def test_blank_and_eof_cancel_before_output_selection(self):
        self.install(convert.CRUSADER_APP, "present")
        for answer in ("  ", EOFError()):
            with self.subTest(answer=answer), patch.object(convert, "find_output") as output:
                self.ask.side_effect = [answer]
                with self.assertRaisesRegex(SystemExit, "ancel"):
                    convert.main()
                output.assert_not_called()

    def test_cli_and_redirected_input_keep_the_command_line_hint(self):
        cases = ((["--crusader", str(self.root / "missing")], True), (["--only", "trees"], True), ([], False))
        for args, tty in cases:
            with self.subTest(args=args, tty=tty):
                sys.argv[1:] = args
                self.terminal.isatty.return_value = tty
                with self.assertRaisesRegex(SystemExit, "Use --crusader"):
                    convert.main()

    def test_interactive_input_still_obeys_output_checks(self):
        game = self.install(convert.STRONGHOLD_APP, "other")
        self.libraries.clear()
        self.install(convert.CRUSADER_APP, "current")
        self.ask.side_effect = [str(game / "Game_Data")]
        with patch.object(convert, "find_output", return_value=str(game / "Game_Data" / "out")):
            with self.assertRaisesRegex(SystemExit, "inside a game data folder"):
                convert.main()
        self.assertFalse((game / "Game_Data" / "out").exists())


if __name__ == "__main__":
    unittest.main()

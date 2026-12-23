import unittest

import helpers  # noqa: F401
import words


class Words(unittest.TestCase):
    def test_marks_case_and_sharp_s_do_not_count(self):
        self.assertEqual(words.share("„Weiß er's?“, fragte sie.", "Weiss ers fragte sie"), 1.0)

    def test_numbers_as_digits_or_words(self):
        self.assertEqual(words.share("Siebenundzwanzig Jahre und 3 Tage.", "27 Jahre und drei Tage."), 1.0)
        self.assertEqual(words.share("Es war 1984.", "Es war neunzehnhundertvierundachtzig."), 1.0)
        self.assertEqual(words.share("1.000 Mann", "tausend Mann"), 0.5)  # "eintausend" is another word
        self.assertEqual(words.number_de(101), "einhunderteins")

    def test_split_compound(self):
        self.assertEqual(words.share("Das Handschuhfach war leer.", "Das Handschuh Fach war leer"), 1.0)

    def test_names_are_compared_loosely_others_are_not(self):
        self.assertEqual(words.share("Kael sah Mira an.", "Cael sah Myra an", ["Kael", "Mira"]), 1.0)
        self.assertEqual(words.share("Kael sah Mira an.", "Kay El sah Mira an", ["Kael"]), 1.0)
        self.assertEqual(words.share("Kael sah Mira an.", "Cael sah Myra an"), 0.5)
        self.assertEqual(words.share("Kael kommt.", "Baum kommt", ["Kael"]), 0.5)

    def test_a_name_heard_in_another_spelling_of_its_sound_is_right(self):
        for heard in ("Kyle", "Cale", "Keil"):
            self.assertEqual(words.share("sagte Kael ärgerlich.", f"sagte {heard} ärgerlich", ["Kael"]), 1.0, heard)
        self.assertEqual(words.share("sagte Kael ärgerlich.", "sagte Bodo ärgerlich", ["Kael"]), 0.667)
        self.assertEqual(words.share("sagte Kael ärgerlich.", "sagte Kyle ärgerlich"), 0.667)

    def test_missing_and_extra_words(self):
        self.assertEqual(words.share("eins zwei drei vier", "eins zwei vier"), 0.75)
        self.assertEqual(words.share("eins zwei drei vier", "eins zwei drei vier fünf"), 0.8)
        self.assertEqual(words.share("Komm jetzt.", ""), 0.0)


if __name__ == "__main__":
    unittest.main()

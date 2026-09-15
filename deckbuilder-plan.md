# Deck Builder — plan projektu

## Cel
Narzędzie, które z **mojej fizycznej kolekcji kart MTG** proponuje gotowe, grywalne talie 60 kart — bez użycia LLM. Deterministycznie, powtarzalnie, z wyjaśnieniem, dlaczego dana karta trafiła do talii.

## Dla kogo
Jeden użytkownik (ja), gra casualowa 1v1 w domu. Nie chodzi o talie turniejowe, tylko o spójne, tematyczne i dające się zagrać.

## Wejście
1. Moja kolekcja — plik CSV w formacie Moxfield/Archidekt (nazwa, set, ilość, foil).
2. Baza danych kart — publiczny zrzut Scryfall (nazwy, kolory, koszt, typ, tekst zasad, rzadkość, legalność).
3. Opcjonalnie: publiczne decklisty (Moxfield / Archidekt) jako źródło wiedzy "co gra z czym".

## Wyjście
- Lista proponowanych talii, każda z:
  - nazwą archetypu (np. "Mono-black Aristocrats"),
  - pełną listą 60 kart (tylko z kolekcji),
  - podziałem stwory / czary / landy i krzywą many,
  - krótkim uzasadnieniem: co jest silnikiem talii, które karty są "klejem", które to finishery,
  - listą 5–10 kart, których brakuje, żeby talia była lepsza (do ewentualnego dokupienia).
- Eksport w formacie do wklejenia do Moxfield/Archidekt.

## Jak to ma działać (koncepcyjnie)

### Krok 1 — Zrozumienie kart
Każdej karcie z kolekcji przypisujemy cechy odczytane z tekstu zasad i typów, np.:
- typ stwora (Wampir, Elf, Anioł, Smok...),
- co robi: usuwa stwory, dociąga karty, przyspiesza manę, daje życie, poświęca, wraca z cmentarza,
- na czym zyskuje: "gdy stwór ginie", "gdy zyskam życie", "gdy rzucę czar", "+1/+1 znaczniki",
- rola w talii: tani stwór / removal / silnik / finisher / land.

### Krok 2 — Rozpoznanie archetypów
Definiujemy listę znanych archetypów (Aristocrats, Lifegain, Elves, Dragons/Burn, Tempo, Gates, Voltron...). Każdy archetyp to zestaw wymagań: kolory, jakie cechy muszą być obecne (silniki), jakie są mile widziane (paliwo), czego unikać.

Dla każdego archetypu liczymy, na ile moja kolekcja jest w stanie go zbudować — i pokazujemy ranking "co da się zrobić z tego, co mam".

### Krok 3 — Składanie talii
Dla wybranego archetypu:
- wybieramy karty z najwyższą "przydatnością" dla archetypu, respektując: max 4 kopie, ilość sztuk w kolekcji, kolory,
- pilnujemy proporcji: ~22–24 stworów/czarów tanich vs drogich (krzywa many), ~22–24 landy, minimum removal,
- domykamy do dokładnie 60 kart,
- każda decyzja jest wyjaśnialna ("dodano X, bo archetyp wymaga poświęcania, a X jest jedynym tanim źródłem").

### Krok 4 — Ocena i braki
- Prosta ocena spójności talii (ile kart realnie współpracuje z silnikiem).
- Lista kart spoza kolekcji, które najbardziej podniosłyby talię (na podstawie publicznych decklist tego archetypu).

## Czego NIE robimy
- Nie używamy LLM do budowania talii (może być ewentualnie na końcu do opisu słownego).
- Nie symulujemy rozgrywek.
- Nie budujemy Commandera w pierwszej wersji (tylko 60 kart, 1v1).
- Nie kupujemy kart automatycznie — tylko podpowiadamy.

## Kolejność prac
1. Wczytanie kolekcji + dopasowanie do bazy Scryfall (obsługa różnych wydań, foil, literówek w nazwach).
2. Tagowanie kart cechami — zacząć od kilkunastu najważniejszych cech, rozszerzać.
3. Zdefiniować 5–6 archetypów ręcznie (Aristocrats, Lifegain, Elves, Dragons, Tempo, Gates).
4. Algorytm składania do 60 z wyjaśnieniami.
5. Eksport do Moxfield/Archidekt.
6. Dopiero potem: import publicznych decklist i statystyka "co gra z czym".

## Kryterium sukcesu
Wrzucam swój CSV, wybieram "Aristocrats", dostaję listę 60 kart, którą mogę od razu wyjąć z pudełka i zagrać — i rozumiem, dlaczego każda karta tam jest.

## Preferencje techniczne (dla wykonawcy)
Stack do wyboru wykonawcy; preferowany .NET/C#. Dane Scryfall trzymane lokalnie. Interfejs: na początek CLI lub prosty web, bez konta i bez chmury.

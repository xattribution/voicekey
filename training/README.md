# The cleanup model

It reads a dictated sentence and marks the words the speaker took back.

1. `gen.py MODEL PARALLEL MINUTES` writes practice sentences with a local model through Ollama. The result used here is `data.jsonl.gz`.
2. `train.py google/electra-small-discriminator=7000` adds made-up slips and real conversational text (SODA, OASST1), and trains the tagger. About 35 minutes on a T4.
3. `export.py MODEL_FOLDER` writes `cleanup.onnx`, `cleanup.txt` and the reference numbers for the tests.

`exam.tsv` guided the training. `final.tsv` was used once, afterwards: 24 of 25 slips fixed, 40 of 40 clean sentences left alone. Run it again with `dotnet run --project Test exam training/final.tsv`.

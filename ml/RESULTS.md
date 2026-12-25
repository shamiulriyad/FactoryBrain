# Predicting remaining life: NASA C-MAPSS FD001

How many cycles an engine has left before it fails, predicted from its sensor readings.
**The data is NASA's simulated jet-engine data, not sewing machines.** The app does not use this model; a factory needs its own machine history to train one.

On NASA's 100 test engines, gradient boosting is off by 11.4 cycles on average (RMSE 15.8). Maintenance by average life is off by 26.9 (RMSE 36.1).

| Model | Test RMSE | Test MAE | Cross-validation RMSE | Cross-validation MAE | Test MAE, 25 engines with 30 cycles or fewer left |
|---|---|---|---|---|---|
| Average of the training data | 41.9 | 34.8 | 41.7 | 37.0 | 69.1 |
| Average life minus age | 36.1 | 26.9 | 30.6 | 19.2 | 26.7 |
| Ridge regression | 17.1 | 14.1 | 17.1 | 13.5 | 15.1 |
| Gradient boosting | 15.8 | 11.4 | 13.2 | 9.3 | 3.0 |

All errors are in cycles; lower is better.

## Method

- Training: 100 engines run to failure, 20,631 rows, 15 sensors that vary.
- Features: the reading, its mean and spread over the last 20 cycles, its drift from the first reading, and the engine's age. Nothing from later cycles.
- Cross-validation is 5-fold by engine: no engine is in both the training and the held-out part.
- The test figures are for one prediction per engine at its last recorded cycle, with NASA's true values. Settings were not tuned on the test engines.
- Remaining life is capped at 125 cycles, as is common for this data. Against the uncapped true values the gradient-boosting RMSE is 16.7.

Data: [CMAPSS Jet Engine Simulated Data](https://data.nasa.gov/dataset/cmapss-jet-engine-simulated-data), NASA.

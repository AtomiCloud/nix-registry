#! /bin/sh
rm .git/hooks/*
# No `|| true`: sg exits 0 when nothing is to be released ("no release necessary"),
# so only a real failure (for example a refused push to main) turns the job red.
sg release -i npm

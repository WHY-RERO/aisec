<?php
declare(strict_types=1);

const MAX_MESSAGE = 16384;
const RATE_LIMIT = 120;

function reply(int $status, string $body = ''): void
{
    http_response_code($status);
    header('Content-Type: text/plain; charset=utf-8');
    header('Cache-Control: no-store');
    echo $body;
    exit;
}

function data_dir(): string
{
    $data = dirname(__DIR__) . '/_aisec_data';
    if (!is_dir($data)) {
        @mkdir($data, 0700, true);
        @file_put_contents("$data/.htaccess", "Require all denied\nDeny from all\n");
    }
    return $data;
}

function rate_limit(string $data): void
{
    $file = "$data/rate-" . substr(hash('sha256', ($_SERVER['REMOTE_ADDR'] ?? '') . '|aisec'), 0, 24);
    $window = intdiv(time(), 60);
    $handle = fopen($file, 'c+');
    if (!$handle || !flock($handle, LOCK_EX)) return;
    [$seen, $count] = array_map('intval', explode(':', stream_get_contents($handle) ?: '0:0') + [0, 0]);
    $count = $seen === $window ? $count + 1 : 1;
    ftruncate($handle, 0);
    rewind($handle);
    fwrite($handle, "$window:$count");
    flock($handle, LOCK_UN);
    fclose($handle);
    if ($count > RATE_LIMIT) reply(429);
}

function read_body(): string
{
    $message = file_get_contents('php://input', false, null, 0, MAX_MESSAGE + 1);
    if ($message === false || strlen($message) > MAX_MESSAGE) reply(413);
    if ($message === '' || preg_match('//u', $message) !== 1) reply(400);
    return $message;
}

function with_locked_json(string $file, callable $change)
{
    $handle = fopen($file, 'c+');
    if (!$handle || !flock($handle, LOCK_EX)) reply(500);
    $state = json_decode(stream_get_contents($handle) ?: '', true);
    [$state, $result] = $change(is_array($state) ? $state : null);
    ftruncate($handle, 0);
    rewind($handle);
    if ($state !== null) fwrite($handle, json_encode($state));
    flock($handle, LOCK_UN);
    fclose($handle);
    if ($state === null) @unlink($file);
    return $result;
}

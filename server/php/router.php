<?php
$path = parse_url($_SERVER['REQUEST_URI'], PHP_URL_PATH);
if (preg_match('#^/v1/pair/([0-9A-F]{32})/(response|accept)$#', $path, $m)) {
    $_GET['room'] = $m[1];
    $_GET['slot'] = $m[2];
    require __DIR__ . '/v1/pair.php';
    return true;
}
if (preg_match('#^/v1/bell/([0-9A-F]{32})(/seen)?$#', $path, $m)) {
    $_GET['room'] = $m[1];
    $_GET['seen'] = $m[2] ?? '';
    require __DIR__ . '/v1/bell.php';
    return true;
}
return false;
